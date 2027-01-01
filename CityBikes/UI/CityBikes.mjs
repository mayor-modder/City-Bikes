// Match the installed UI toolchain: React is a window external.
const { createElement, useState } = window.React;

// Google's Material Icons directions_bike, Apache-2.0 (material-icons.LICENSE.txt).
const bicycleGlyph = "M15.5 5.5c1.1 0 2-.9 2-2s-.9-2-2-2-2 .9-2 2 .9 2 2 2zM5 12c-2.8 0-5 2.2-5 5s2.2 5 5 5 5-2.2 5-5-2.2-5-5-5zm0 8.5c-1.9 0-3.5-1.6-3.5-3.5s1.6-3.5 3.5-3.5 3.5 1.6 3.5 3.5-1.6 3.5-3.5 3.5zm5.8-10l2.4-2.4.8.8c1.3 1.3 3 2.1 5.1 2.1V9c-1.5 0-2.7-.6-3.6-1.5l-1.9-1.9c-.5-.4-1-.6-1.6-.6s-1.1.2-1.4.6L7.8 8.4c-.4.4-.6.9-.6 1.4 0 .6.2 1.1.6 1.4L11 14v5h2v-6.2l-2.2-2.3zM19 12c-2.8 0-5 2.2-5 5s2.2 5 5 5 5-2.2 5-5-2.2-5-5-5zm0 8.5c-1.9 0-3.5-1.6-3.5-3.5s1.6-3.5 3.5-3.5 3.5 1.6 3.5 3.5-1.6 3.5-3.5 3.5z";
const row = {display: "flex", flexDirection: "row", alignItems: "center"};
const card = {backgroundColor: "rgba(6,10,16,.55)", borderRadius: "8rem", padding: "12rem", marginBottom: "8rem"};
const title = {fontSize: "var(--fontSizeL)", fontWeight: "bold", marginBottom: "8rem"};
const subtle = {fontSize: "var(--fontSizeS)", color: "var(--textColorDim)"};
const cell = {flex: "1 1 0", minWidth: 0, marginRight: "8rem"};
const number = value => value.toLocaleString();

const stateKeys = {
  "Collecting vehicles": "state.CityBikesCollecting",
  "Loading vehicles": "state.CityBikesLoading",
  "Collection delayed": "state.CityBikesCollectionDelayed",
  "Finding delivery route": "state.CityBikesFindingDeliveryRoute",
  "Delivery delayed": "state.CityBikesDeliveryDelayed",
  "Delivering vehicles": "state.CityBikesDelivering",
  "Returning to depot": "state.CityBikesReturning",
  "Recovering cargo": "state.CityBikesRecovering",
  "Waiting for service": "state.CityBikesWaiting",
  "Rented": "ui.rented",
  "Available": "ui.available",
  "Station initializing": "inspector.initializing",
  "Depot": "inspector.depot",
  "Recovery location": "inspector.recovery",
  "Delivery destination": "inspector.destination",
  "Awaiting collection": "inspector.collection",
  "In redistribution": "inspector.moving"
};
let languageBinding;
function useText() {
  const raw = languageBinding ? window["cs2/api"].useValue(languageBinding) : null;
  let messages;
  if (raw && raw !== "{}") {
    try { messages = JSON.parse(raw); } catch {}
  }
  return (key, fallback, values) => {
    const text = messages?.[key] || fallback;
    return values ? text.replace(/\{(\w+)\}/g, (token,name) => values[name] ?? token) : text;
  };
}

function registerNativeBudget(registry, api) {
  const {cloneElement, isValidElement} = window.React;
  if (!cloneElement || !isValidElement) return;

  const economy = "game-ui/game/components/economy-panel/";
  const budget = economy + "budget-page/";
  let Section, Detail, Chart, NumberField;
  try {
    Section = registry.get(budget + "budget-section/budget-section.tsx", "BudgetSection");
    Detail = registry.get(budget + "budget-item-detail/budget-item-detail.tsx", "BudgetItemDetail");
    Chart = registry.get(budget + "budget-chart/budget-chart.tsx", "BudgetChart");
    NumberField = registry.get(economy + "components/money-field/money-field.tsx", "NumberField");
  } catch {
    return;
  }
  if (!Section || typeof Detail !== "function" || typeof Chart !== "function" || typeof NumberField !== "function") return;
  const ratesBinding = api.bindValue("CityBikes", "budgetRates", null);

  // Traverse only the returned element tree. The original components still render their own rows.
  function visit(tree, update) {
    if (Array.isArray(tree)) {
      const next = tree.map(child => visit(child, update));
      return next.every((child, i) => child === tree[i]) ? tree : next;
    }
    if (!isValidElement(tree)) return tree;
    const next = update(tree);
    const children = visit(next.props.children, update);
    return children === next.props.children ? next : cloneElement(next, {children});
  }

  function addRows(section, item, rates, expense) {
    const values = Array.from(section.props.values);
    const sources = item.sources.slice();
    const append = (id, amount, at = sources.length) => {
      sources.splice(at, 0, {id, index:values.length, hideWhenZero:false});
      values.push(amount);
    };
    if (expense) {
      const index = sources.findIndex(source => source.id === "ServiceUpkeep");
      const nativeIndex = sources[index].index;
      const stationShare = Math.min(Math.max(0, -values[nativeIndex]), rates.stations);
      values[nativeIndex] += stationShare;
      append("CityBikesStationUpkeep", -stationShare, index + 1);
      append("CityBikesFleetUpkeep", -rates.fleet);
    } else {
      append("CityBikesRentalFees", rates.rentals);
    }
    const updated = {...item, sources};
    return {item:updated, values, items:section.props.items.map(entry => entry === item ? updated : entry)};
  }

  function CityBikesBudgetChart({cityBikesBudget, ...props}) {
    const {incomeId, expenseId, rentals, fleet} = cityBikesBudget;
    return visit(Chart(props), element => {
      const data = element.props.data;
      if (!Array.isArray(data?.datasets)) return element;
      const datasets = data.datasets.map(dataset => {
        const delta = dataset.stack === "income" && dataset.label === incomeId ? rentals :
          dataset.stack === "expenses" && dataset.label === expenseId ? fleet : 0;
        return delta ? {...dataset, data:[dataset.data[0] + delta, ...dataset.data.slice(1)]} : dataset;
      });
      return cloneElement(element, {data:{...data, datasets}});
    });
  }

  registry.extend(budget + "budget-page.tsx", "BudgetPage", NativeBudgetPage => {
    if (typeof NativeBudgetPage !== "function") return NativeBudgetPage;
    return function CityBikesBudgetPage(props) {
      const rates = api.useValue(ratesBinding);
      const native = NativeBudgetPage(props);
      if (!rates || ![rates.rentals, rates.fleet, rates.stations].every(value => Number.isFinite(value) && value >= 0)) return native;

      let income, expenses, balance, chart;
      let feeGroup, upkeepGroup;
      visit(native, element => {
        if (element.type === Section && Array.isArray(element.props.items) && Array.isArray(element.props.values)) {
          const item = element.props.items.find(item => item.active !== false &&
            item.sources?.some(source => source.id === "FeePublicTransport"));
          if (item) { income = element; feeGroup = item; }
          const upkeep = element.props.items.find(item => item.active !== false &&
            item.sources?.some(source => source.id === "ServiceUpkeep" && Number.isFinite(element.props.values[source.index])));
          if (upkeep) { expenses = element; upkeepGroup = upkeep; }
        } else if (element.type === NumberField && element.props.importance === "primary") {
          balance = element;
        } else if (element.type === Chart) {
          chart = element;
        }
        return element;
      });
      if (!feeGroup || !upkeepGroup || !chart || !balance ||
          ![income.props.total, expenses.props.total, balance.props.value].every(Number.isFinite)) return native;

      const incomeView = addRows(income, feeGroup, rates, false);
      const expenseView = addRows(expenses, upkeepGroup, rates, true);
      const cityBikesBudget = {incomeId:feeGroup.id, expenseId:upkeepGroup.id, rentals:rates.rentals, fleet:rates.fleet};
      return visit(native, element => {
        if (element === income) return cloneElement(element, {items:incomeView.items, values:incomeView.values,
          total:element.props.total + rates.rentals});
        if (element === expenses) return cloneElement(element, {items:expenseView.items, values:expenseView.values,
          total:element.props.total - rates.fleet});
        if (element === balance) return cloneElement(element, {value:element.props.value + rates.rentals - rates.fleet});
        if (element === chart) return createElement(CityBikesBudgetChart, {...element.props, cityBikesBudget});
        if (element.type === Detail) {
          const id = element.props.item?.id;
          const view = id === feeGroup.id ? incomeView : id === upkeepGroup.id ? expenseView : null;
          if (view) return cloneElement(element, {item:view.item, values:view.values});
        }
        return element;
      });
    };
  });
}

function registerCityBikesPanel(registry, api, {Button, Panel, Tooltip}, selectOnly) {
  const group = "CityBikes";
  const visible = api.bindValue(group, "panelVisible", false);
  const dashboard = api.bindValue(group, "dashboard", null);
  const fleetStatus = api.bindValue(group, "fleetStatus", null);
  const removal = api.bindValue(group, "removal", "Idle");
  const remaining = api.bindValue(group, "remaining", 0);
  const moneyPath = "game-ui/game/components/economy-panel/components/money-field/money-field.tsx";
  const inputPath = "game-ui/common/input/text/text-input.tsx";
  const NumberField = registry.get(moneyPath, "NumberField");
  const TextInput = registry.get(inputPath, "TextInput");
  const Scrollable = registry.get("game-ui/common/scrolling/scrollable.tsx", "Scrollable");
  const InfoSectionFoldout = registry.get("game-ui/game/components/selected-info-panel/shared-components/info-section/info-section-foldout.tsx",
    "InfoSectionFoldout");
  const {Money} = registry.get("game-ui/common/localization/unit.ts", "Unit");
  const useNumberFormat = registry.get("game-ui/common/localization/localized-number.tsx", "useNumberFormat");
  const setOpen = open => api.trigger(group, "setPanelVisible", open);

  function ToolbarButton() {
    const open = api.useValue(visible);
    return createElement(Tooltip, {tooltip: "City Bikes"},
      createElement(Button, {variant: "floating", selected: open, onSelect: () => setOpen(!open), "aria-label": "City Bikes"},
        createElement("svg", {viewBox: "0 0 24 24", width: "24rem", height: "24rem", "aria-hidden": true},
          createElement("path", {d: bicycleGlyph, fill: "white"}))));
  }

  function FareControl({fare, maxFare, draftFare, onEdit, onApply}) {
    const t = useText();
    const formatMoney = useNumberFormat(Money);
    const [prefix, suffix] = formatMoney(0).split("0");
    const input = draftFare ?? String(fare);
    const amount = /^\d+$/.test(input) ? Number(input) : NaN;
    const valid = Number.isSafeInteger(amount) && amount <= maxFare;
    const canApply = valid && amount !== fare;
    const apply = () => { if (canApply) onApply(amount); };
    return createElement("div", {style: card},
      createElement("div", {style: title}, t("ui.fare","Rental fare")),
      createElement("div", {style: row},
        prefix && createElement("span", {style: {marginRight: "5rem"}}, prefix),
        createElement(TextInput, {
          value: input, inputMode: "numeric", maxLength: String(maxFare).length, debugName: "City Bikes rental fare",
          "aria-label": t("ui.fareAccessible","City Bikes fare per ride"), style: {
            width: "84rem", height: "34rem", marginRight: suffix ? "5rem" : "10rem", padding: "4rem 8rem",
            backgroundColor: "#0b141e", color: "var(--textColor)", border: "1rem solid #507c99",
            borderRadius: "4rem", fontSize: "var(--fontSizeM)", textAlign: "right"
          },
          onChange: event => onEdit(event.target.value), onKeyDown: event => { if (event.keyCode === 13) apply(); }
        }),
        suffix && createElement("span", {style: {marginRight: "10rem"}}, suffix),
        createElement("span", {style: {flex: 1}},
          !valid ? t("ui.range","Enter 0 to {max}",{max:maxFare}) : amount === 0 ? t("ui.free","Free rides") : t("ui.perRide","per ride")),
        createElement(Button, {variant: "primary", disabled: !canApply, onSelect: apply}, t("ui.apply","Apply fare"))),
      createElement("div", {style: {...subtle, marginTop: "8rem"}},
        t("ui.newOffers","Applies to new bike and scooter offers across the city.")));
  }

  function FleetStatusCard({fleet}) {
    function inspectStation(entity) {
      setOpen(false);
      selectOnly(entity);
    }
    const t = useText();
    const stationSummary = fleet && t("ui.emptyCount","{empty} of {total} stations empty",{empty:number(fleet.emptyStations.length),total:number(fleet.stationCount)});
    return createElement("div", {style: card},
      createElement("div", {style: {...row, marginBottom: "8rem", flexWrap: "wrap"}},
        createElement("div", {style: {...title, marginBottom: 0, flexGrow: 1}}, t("ui.fleet","Fleet status")),
        fleet && (fleet.vanAvailable
          ? createElement(Button, {variant: "text", onSelect: () => api.trigger(group, "followVan")}, t("ui.followVan","Follow a delivery vehicle"))
          : createElement("div", {style: subtle}, t("ui.noVans","No active delivery vehicles")))),
      fleet ? createElement("div", null,
        createElement("div", {style: row},
          ...[[t("ui.total","Total vehicles"), fleet.total], [t("ui.rented","Rented"), fleet.rented], [t("ui.available","Available"), fleet.available]].map(([label, value]) =>
            createElement("div", {key: label, style: cell},
              createElement("div", {style: subtle}, label),
              createElement("div", {style: {fontSize: "var(--fontSizeXL)", fontWeight: "bold"}}, number(value))))),
        fleet.stationCount > 0 && createElement("div", {style: {marginTop: "8rem"}},
          fleet.emptyStations.length > 0
            ? createElement(InfoSectionFoldout, {header: stationSummary},
                createElement("ul", {"aria-label": t("ui.empty","Empty stations"), style: {margin: 0, padding: 0, listStyle: "none"}},
                  ...fleet.emptyStations.map(({entity, name, address}) => createElement("li", {
                    key: entity.index + ":" + entity.version, style: {padding: "5rem 4rem"}
                  }, createElement(Button, {variant: "text", style: {alignSelf: "flex-start"}, onSelect: () => inspectStation(entity)}, name),
                    address && createElement("div", {style: subtle}, address)))))
            : createElement("div", {style: subtle}, stationSummary)))
        : createElement("div", {style: subtle}, t("ui.loadingFleet","Waiting for fleet data")));
  }

  function ChartSeries(t,{hourly, metric, label, color, format}) {
    const peak = Math.max(...hourly.map(hour => hour[metric]));
    const newest = hourly[hourly.length - 1].hour;
    const offset = 24 - hourly.length;
    return createElement("div", {style: {marginBottom: "8rem"}},
      createElement("div", {style: {...row, justifyContent: "space-between", marginBottom: "4rem"}},
        createElement("span", {style: {fontWeight: "bold"}}, label),
        createElement("span", {style: subtle}, t("ui.peak","Hourly peak {value}",{value:format(peak)}))),
      createElement("div", {style: {position: "relative", height: "50rem", backgroundColor: "rgba(0,0,0,.25)", borderRadius: "4rem"}},
        createElement("svg", {viewBox: "0 0 240 50", preserveAspectRatio: "none", width: "100%", height: "50rem",
          style: {display: "block"}, "aria-label": t("ui.byHour","{metric} by hour",{metric:label})},
          ...hourly.map((hour, index) => {
            const height = peak ? Math.max(1, 50 * hour[metric] / peak) : 1;
            return createElement("rect", {key: hour.hour, x: 10 * (offset + index) + 1, y: 50 - height,
              width: 8, height, fill: color});
          })),
        ...hourly.map((hour, index) => {
          const age = newest - hour.hour;
          const when = age ? t("ui.hoursAgo","{hours} hours ago",{hours:age}) : t("ui.currentHour","Current hour");
          return createElement(Tooltip, {key: hour.hour, tooltip: when + " · " + format(hour[metric])},
            createElement("div", {style: {position: "absolute", top: 0, bottom: 0,
              left: (offset + index) * 100 / 24 + "%", width: "4.166667%"}}));
        })));
  }

  function historyRow(t, label, period, targetHours) {
    const hours = Math.floor(period.coveredHours);
    const coverage = period.completeCoverage || hours >= targetHours ? "" : hours > 0 ? t("ui.hoursTracked","{hours} hours tracked",{hours}) : t("ui.shortHistory","Less than 1 hour tracked");
    return createElement("div", {style: {...row, marginTop: "5rem"}},
      createElement("div", {style: {...cell, flex: "2 1 0"}},
        label, coverage && createElement("div", {style: subtle}, coverage)),
      createElement("div", {style: cell}, number(period.pickups)),
      createElement("div", {style: cell}, createElement(NumberField, {value: period.revenue})));
  }

  function RentalActivity({history}) {
    const t = useText();
    const formatMoney = useNumberFormat(Money);
    const hourly = history?.hourly;
    return createElement("div", {style: card},
      createElement("div", {style: title}, t("ui.activity","Rental activity")),
      hourly?.length
        ? createElement("div", null,
            ChartSeries(t,{hourly, metric: "pickups", label: t("ui.rentals","Rentals"), color: "#5ccef3", format: number}),
            ChartSeries(t,{hourly, metric: "revenue", label: t("ui.income","Income"), color: "#f8c875", format: formatMoney}),
            createElement("div", {style: {...row, ...subtle, justifyContent: "space-between"}},
              createElement("span", null, t("ui.hoursAgo","{hours} hours ago",{hours:23})), createElement("span", null, t("ui.now","Now"))),
            createElement("div", {style: {...subtle, marginTop: "4rem"}}, t("ui.partialHour","Totals include the current hour to date.")),
            createElement("div", {style: {...row, ...subtle, marginTop: "12rem"}},
              createElement("span", {style: {...cell, flex: "2 1 0"}}, t("ui.period","Period")),
              createElement("span", {style: cell}, t("ui.rentals","Rentals")), createElement("span", {style: cell}, t("ui.income","Income"))),
            historyRow(t, t("ui.day","Last 24 hours"), history.lastDay, 24),
            historyRow(t, t("ui.week","Last 7 days"), history.lastWeek, 168))
        : createElement("div", {style: subtle}, t("ui.history","Rental history starts when this city runs with the panel update.")));
  }

  const periodCell = {...cell, flex: "1.45 1 0"};
  const netCell = {...cell, textAlign: "center"};

  function budgetRow(t, label, month) {
    const result = month.net > 0 ? t("ui.surplus","Surplus") : month.net < 0 ? t("ui.subsidy","Subsidy") : t("ui.balanced","Break-even");
    return createElement("div", {style: {marginTop: "5rem"}},
      createElement("div", {style: row},
        createElement("div", {style: periodCell}, label),
        createElement("div", {style: cell}, createElement(NumberField, {value: month.rentalIncome})),
        createElement("div", {style: cell}, createElement(NumberField, {value: -month.fleetMaintenance})),
        createElement("div", {style: cell}, createElement(NumberField, {value: -month.stationUpkeep})),
        createElement("div", {style: netCell}, createElement(NumberField, {value: month.net, importance: "secondary"}))),
      createElement("div", {style: {...row, ...subtle, alignItems: "flex-start"}},
        createElement("div", {style: periodCell}, t("ui.rentalCount","{count} rentals",{count:number(month.pickups)})),
        ...Array.from({length: 3}, (_, index) => createElement("div", {key: index, style: cell, "aria-hidden": true})),
        createElement("div", {style: netCell}, result)));
  }

  function OperatingBudget({monthToDate, lastCompleteMonth}) {
    const t = useText();
    const formatMoney = useNumberFormat(Money);
    return createElement("div", {style: {...card, marginBottom: 0}},
      createElement("div", {style: title}, t("ui.budget","Operating budget")),
      monthToDate || lastCompleteMonth
        ? createElement("div", null,
            createElement("div", {style: {...row, ...subtle}},
              createElement("div", {style: periodCell}, t("ui.period","Period")),
              ...[t("ui.rentalIncome","Rental income"), t("ui.fleetCost","Fleet upkeep"), t("ui.stationCost","Station upkeep")].map(label =>
                createElement("div", {key: label, style: cell}, label)),
              createElement("div", {style: netCell}, t("ui.net","Net"))),
            monthToDate && budgetRow(t, t("ui.thisMonth","Month to date"), monthToDate),
            lastCompleteMonth && budgetRow(t, t("ui.lastMonth","Last complete month"), lastCompleteMonth),
            createElement("div", {style: {...subtle, marginTop: "8rem"}},
              t("ui.estimate","Station upkeep is the estimated City Bikes share of Roads upkeep.")),
            lastCompleteMonth?.suggestedFare != null &&
              createElement("div", {style: subtle},
                t("ui.breakEven","Estimated break-even at last month's ridership {fare} per ride.",{fare:formatMoney(lastCompleteMonth.suggestedFare)})))
        : createElement("div", {style: subtle}, t("ui.loadingBudget","Waiting for operating data")));
  }

  function RemovalProgress() {
    const t = useText();
    const phase = api.useValue(removal);
    const count = api.useValue(remaining);
    if (phase === "Ready")
      return createElement("div", {style: card}, t("ui.cleaned","Cleanup complete. Save under a new name, exit the game, then disable City Bikes before loading the new save."));
    if (phase === "Blocked")
      return createElement("div", {style: card}, t("ui.blocked","Could not verify cleanup. Keep City Bikes enabled and reload your backup."));
    return createElement("div", {style: card},
      createElement("div", {style: title}, t("ui.removing","Keep the simulation running until cleanup finishes.")),
      phase === "Draining" && count > 0
        ? t("ui.waitRiders","Rentals and reservations remaining") + " " + count
        : t("ui.waitCleanup","Clearing vehicles and stations") + (count ? " (" + count + ")" : ""));
  }

  function CityBikesPanel() {
    const t = useText();
    const data = api.useValue(dashboard);
    const fleet = api.useValue(fleetStatus);
    const phase = api.useValue(removal);
    const [draftFare, setDraftFare] = useState(null);
    const close = () => setOpen(false);
    function applyFare(fare) {
      api.trigger(group, "setFare", fare);
      setDraftFare(null);
    }
    return createElement(Panel, {
      onClose: close,
      style: {position: "absolute", left: "12rem", top: "62rem", width: "625rem", maxWidth: "95vw"},
      header: "City Bikes"
    },
    createElement(Scrollable, {style: {maxHeight: "calc(100vh - 160rem)"}},
      createElement("div", {style: {padding: "8rem"}},
        phase !== "Idle" ? createElement(RemovalProgress) : data
          ? createElement("div", null,
              createElement(FareControl, {fare: data.fare, maxFare: data.maxFare,
                draftFare, onEdit: setDraftFare, onApply: applyFare}),
              createElement(RentalActivity, {history: data.history}),
              createElement(FleetStatusCard, {fleet}),
              createElement(OperatingBudget, {monthToDate: data.monthToDate, lastCompleteMonth: data.lastCompleteMonth}))
          : createElement("div", {style: card}, t("ui.loadingCity","Waiting for city data")))));
  }

  function PanelHost() {
    return api.useValue(visible) ? createElement(CityBikesPanel) : null;
  }

  registry.append("GameTopLeft", ToolbarButton);
  registry.append("Game", PanelHost);
}

export default function register(registry) {
  const base="game-ui/game/components/selected-info-panel/";
  const InfoSection=registry.get(base+"shared-components/info-section/info-section.tsx","InfoSection");
  const InfoRow=registry.get(base+"shared-components/info-row/info-row.tsx","InfoRow");
  const CapacityBar=registry.get(base+"shared-components/capacity-bar/capacity-bar.tsx","CapacityBar");
  const BikeInventorySection=({kind,amount,capacity,status,destination,destinationEntity,rentals=0,incoming=0,destinationLabel,destinationText,publicParked=0,publicCapacity=0}) => {
    const t = useText();
    return createElement(InfoSection,{disableFocus:!!destinationEntity},
    createElement(InfoRow,{left:kind!=="vehicle"?t("ui.stock","Vehicles available"):t("ui.cargo","Vehicles onboard")}),
    createElement(CapacityBar,{progress:amount,max:capacity,plain:true},t("ui.vehicles","{count} / {capacity} vehicles",{count:amount,capacity})),
    !!status&&createElement(InfoRow,{left:t("ui.status","Status"),right:t(stateKeys[status], status)}),
    kind==="vehicle"&&!!destinationLabel&&entityRow(t(stateKeys[destinationLabel], destinationLabel), destination, destinationEntity, destinationText||t("ui.awaiting","Awaiting destination")),
    kind==="station"&&createElement(InfoRow,{left:t("ui.incoming","Vehicles on the way"),right:number(incoming)}),
    kind==="station"&&createElement(InfoRow,{left:t("ui.stationRentals","Rentals in the last 24 hours"),right:number(rentals)}),
    kind!=="vehicle"&&publicCapacity>0&&createElement(InfoRow,{left:t("ui.parking","Public bicycle parking")}),
    kind!=="vehicle"&&publicCapacity>0&&createElement(CapacityBar,{progress:publicParked,max:publicCapacity,plain:true},t("ui.spaces","{count} / {capacity} spaces",{count:publicParked,capacity:publicCapacity})));
  };
  const LocalizedEntityName=registry.get("game-ui/common/localization/localized-entity-name.tsx","LocalizedEntityName");
  function selectOnly(entity) {
    api.trigger("selectedInfo", "selectEntity", entity);
  }

  const InfoLink = registry.get(base+"shared-components/info-link/info-link.tsx", "InfoLink");
  function entityRow(left, value, entity, fallback) {
    const name = value ? createElement(LocalizedEntityName, {value}) : fallback;
    return value && entity
      ? createElement(InfoRow, {left, link:createElement(InfoLink, {onSelect:() => selectOnly(entity)}, name)})
      : createElement(InfoRow, {left, right:name});
  }
  const SharedRentalSection=({renter,renterEntity,station,stationEntity,status})=> {
    const t = useText();
    return createElement(InfoSection,{disableFocus:!!(stationEntity || renterEntity)},
    renter&&entityRow(t("ui.renter","Renter"), renter, status==="Rented" ? renterEntity : null),
    entityRow(t("ui.home","Home station"), station, stationEntity, t("ui.removed","Station removed")),
    createElement(InfoRow,{left:t("ui.rentalStatus","Rental status"),right:t(stateKeys[status], status)}));
  };
  const api=window["cs2/api"];
  languageBinding=api?.bindValue("CityBikes","messages","{}");
  const privateVehicleType = "Game.UI.InGame.PrivateVehicleSection";
  const sharedRentalType = "Bikeshareprototype.SharedRentalSection";
  const selectedInfo = window["cs2/bindings"]?.selectedInfo;
  function sharedVehicleOverride(NativePrivateVehicle) {
    if (!NativePrivateVehicle || !selectedInfo || !api) return {};
    const labels = registry.get("game-ui/common/localization/loc.generated.ts", "Loc").SelectedInfoPanel;
    const NavigationScope = registry.get("game-ui/common/focus/auto-navigation-scope.tsx", "AutoNavigationScope");
    const Paragraphs = registry.get("game-ui/common/text/formatted-paragraphs.tsx", "FormattedParagraphs");

    function linkedRow(label, name, entity) {
      return createElement(InfoRow, {subRow: true, left: createElement(label), link:
        createElement(InfoLink, {onSelect: () => entity && selectedInfo.selectEntity(entity)},
          createElement(LocalizedEntityName, {value: name}))});
    }

    function SharedPrivateVehicle({group, tooltipKeys, tooltipTags, vehicleKey, stateKey, nextStop, keeper, keeperEntity}) {
      const tooltip = selectedInfo.useGeneratedTooltipParagraphs(group, tooltipKeys, tooltipTags, true);
      return createElement(InfoSection, {
        tooltip: tooltip && createElement(Paragraphs, {text: tooltip}),
        disableFocus: !!(nextStop?.entity || keeper)
      }, createElement(NavigationScope, null,
        createElement(InfoRow, {uppercase: true, left: createElement(labels.PRIVATE_VEHICLE_TITLE, {hash: vehicleKey}),
          right: createElement(labels.VEHICLE_STATES, {hash: stateKey})}),
        createElement(InfoRow, {subRow: true, left: createElement(labels.OWNED_BY), right: "City Bikes"}),
        nextStop?.entity && linkedRow(labels.DESTINATION, nextStop.name, nextStop.entity),
        keeper && linkedRow(labels.DRIVER, keeper, keeperEntity)));
    }

    return {[privateVehicleType]: props => {
      const sections = api.useValue(selectedInfo.middleSections$);
      const shared = sections?.some(section => section?.__Type === sharedRentalType);
      return createElement(shared ? SharedPrivateVehicle : NativePrivateVehicle, props);
    }};
  }
  const split=api?.bindValue("CityBikes","stationParkingSplit",false);
  registry.extend(base+"selected-info-sections/selected-info-sections.tsx","selectedInfoSectionComponents",current=>({
    ...current,
    ...sharedVehicleOverride(current[privateVehicleType]),
    ...(split&&current["Game.UI.InGame.ParkingSection"]?{"Game.UI.InGame.ParkingSection":props=>api.useValue(split)?null:createElement(current["Game.UI.InGame.ParkingSection"],props)}:{}),"Bikeshareprototype.BikeInventorySection":BikeInventorySection,
    [sharedRentalType]:SharedRentalSection
  }));
  if(api){
    const ui = window["cs2/ui"];
    if (ui) registerCityBikesPanel(registry, api, ui, selectOnly);
    registerNativeBudget(registry, api);
    const states=api.bindValue("CityBikes","distributionVehicleStates","{}");
    registry.extend(base+"selected-info-sections/shared-sections/vehicles-section/vehicles-section.tsx","VehicleItem",NativeVehicleItem=>props=>{
      const encoded=api.useValue(states);let values={};
      try{values=JSON.parse(encoded)||{};}catch{}
      const vehicle=props.vehicle,entity=vehicle?.entity;
      const status=entity&&values[`${entity.index}:${entity.version}`];
      return createElement(NativeVehicleItem,typeof status==="string"?{...props,vehicle:{...vehicle,stateKey:status}}:props);
    });
  }
  console.log("City Bikes inventory bars registered");
}
