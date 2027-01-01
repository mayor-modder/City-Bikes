import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs/promises";
import vm from "node:vm";

test("native capacity bars show available station stock and actual vehicle cargo", async () => {
  const code = await fs.readFile(new URL("./CityBikes.mjs", import.meta.url), "utf8");
  const createElement = (type, props, ...children) => ({type, props: props || {}, children});
  const context=vm.createContext({console,window:{React:{createElement}}});
  const mod = new vm.SourceTextModule(code,{context});
  await mod.link(name => {throw new Error("UI output must use the game-provided window externals: "+name);});await mod.evaluate();
  let components={existing: "keep"};
  const registry={get(path,name){return name;},extend(path,name,apply){assert.equal(name,"selectedInfoSectionComponents");components=apply(components);}};
  mod.namespace.default(registry);
  assert.equal(components.existing,"keep");
  const render=components["Bikeshareprototype.BikeInventorySection"];
  assert.equal(typeof render,"function");
  for(const [kind,amount,capacity,label] of [["station",22,28,"Vehicles available"],["vehicle",5,8,"Vehicles onboard"],["vehicle",32,200,"Vehicles onboard"],["station",0,28,"Vehicles available"]]) {
    const view=render({kind,amount,capacity});
    assert.equal(view.type,"InfoSection");
    assert.equal(view.children[0].type,"InfoRow");assert.equal(view.children[0].props.left,label);
    const bar=view.children[1];assert.equal(bar.type,"CapacityBar");assert.equal(bar.props.progress,amount);assert.equal(bar.props.max,capacity);assert.equal(bar.props.plain,true);
    assert.equal(bar.children[0],`${amount} / ${capacity} vehicles`);
  }
});


test("rental inspector displays renter and home station without stale ownership", async () => {
  const code=await fs.readFile(new URL("./CityBikes.mjs",import.meta.url),"utf8");
  const calls=[];
  const api={bindValue:()=>null,trigger:(...args)=>calls.push(args)};
  const context=vm.createContext({console,window:{"cs2/api":api,React:{createElement:(type,props,...children)=>({type,props:props||{},children})}}});
  const mod=new vm.SourceTextModule(code,{context});await mod.link(()=>{});await mod.evaluate();
  let components={};
  mod.namespace.default({get:(path,name)=>name==="focusEntity" ? entity=>calls.push(["focus",entity]) : name,extend:(path,name,apply)=>{if(name==="selectedInfoSectionComponents") components=apply(components);}});
  const render=components["Bikeshareprototype.SharedRentalSection"];
  assert.equal(typeof render,"function");
  const renter={name:"Sam Rider"},station={name:"Central Station"};
  const rented=render({renter,station,status:"Rented"});
  assert.equal(rented.children[0].props.left,"Renter");
  assert.equal(rented.children[0].props.right.type,"LocalizedEntityName");
  assert.equal(rented.children[0].props.right.props.value,renter);
  assert.equal(rented.children[1].props.left,"Home station");
  assert.equal(rented.children[1].props.right.props.value,station);
  const renterEntity={index:17,version:4};
  const row=render({renter,renterEntity,station,status:"Rented"}).children[0];
  assert.equal(row.props.link.type,"InfoLink");
  assert.equal(row.props.link.children[0].props.value,renter);
  row.props.link.props.onSelect();
  assert.deepEqual(calls,[["selectedInfo","selectEntity",renterEntity]]);
  const stationEntity={index:12,version:2};
  for (const status of ["Rented", "Available"]) {
    const home=render({station,stationEntity,status}).children[1].props.link;
    calls.length=0;
    assert.equal(home.children[0].props.value,station);
    home.props.onSelect();
    assert.deepEqual(calls,[["selectedInfo","selectEntity",stationEntity]]);
  }
  const vehicle=components["Bikeshareprototype.BikeInventorySection"];
  const delivery=vehicle({kind:"vehicle",destination:station,destinationEntity:stationEntity,destinationLabel:"Delivery destination"});
  const link=delivery.children[3].props.link;
  calls.length=0;
  assert.equal(link.children[0].props.value,station);
  link.props.onSelect();
  assert.deepEqual(calls,[["selectedInfo","selectEntity",stationEntity]]);
  assert.equal(render({station:null,status:"Rented"}).children[1].props.link,undefined);
  assert.ok(!delivery.children[4] && !delivery.children[5]);
  const returned=render({renter:null,renterEntity,station,status:"Available"});
  assert.ok(!returned.children[0]);
  assert.equal(returned.children[2].props.right,"Available");
});


test("distribution inspector distinguishes delivery destination from depot return", async()=>{
  const code=await fs.readFile(new URL("./CityBikes.mjs",import.meta.url),"utf8");
  const context=vm.createContext({console,window:{React:{createElement:(type,props,...children)=>({type,props:props||{},children})}}});
  const mod=new vm.SourceTextModule(code,{context});await mod.link(()=>{});await mod.evaluate();let components={};
  mod.namespace.default({get:(path,name)=>name,extend:(path,name,apply)=>{components=apply(components);}});
  const render=components["Bikeshareprototype.BikeInventorySection"],destination={name:"Central station"};
  const delivery=render({kind:"vehicle",amount:3,capacity:8,status:"Delivering vehicles",destination,destinationLabel:"Delivery destination"});
  assert.equal(delivery.children[2].props.left,"Status");assert.equal(delivery.children[2].props.right,"Delivering vehicles");
  assert.equal(delivery.children[3].props.left,"Delivery destination");assert.equal(delivery.children[3].props.right.props.value,destination);
  const home=render({kind:"vehicle",amount:0,capacity:8,status:"Returning to depot",destination,destinationLabel:"Depot"});
  assert.equal(home.children[2].props.right,"Returning to depot");assert.equal(home.children[3].props.left,"Depot");
  const recovery={kind:"vehicle",destinationLabel:"Recovery location",destination:null,status:"Recovering cargo"};
  const location="Map position (X -2200, Z 3400)";
  assert.equal(render({...recovery,destinationText:location}).children[3].props.right,location);
  assert.equal(render(recovery).children[3].props.right,"Awaiting destination");
  const station=render({kind:"station",amount:3,capacity:30});assert.equal(station.children[2],false);
});


test("station split shows public racks and pending registration",async()=>{
  const code=await fs.readFile(new URL("./CityBikes.mjs",import.meta.url),"utf8");
  const context=vm.createContext({console,window:{React:{createElement:(type,props,...children)=>({type,props:props||{},children})}}});
  const mod=new vm.SourceTextModule(code,{context});await mod.link(()=>{});await mod.evaluate();let components={};
  mod.namespace.default({get:(path,name)=>name,extend:(path,name,apply)=>{components=apply(components);}});
  const render=components["Bikeshareprototype.BikeInventorySection"];
  const view=render({kind:"station",amount:400,capacity:400,incoming:2,rentals:37,publicParked:4,publicCapacity:52});
  assert.equal(view.children[4].props.right,"2");
  assert.equal(view.children[5].props.right,"37");
  const empty=render({kind:"station",amount:0,capacity:16});
  assert.equal(empty.children[4].props.right,"0");
  assert.equal(empty.children[5].props.right,"0");
  assert.equal(empty.children[6],false);
  assert.equal(empty.children[7],false);
  assert.equal(view.children[6].props.left,"Public bicycle parking");
  assert.equal(view.children[7].props.progress,4);assert.equal(view.children[7].props.max,52);
  const pending=render({kind:"stationPending",amount:0,capacity:0,status:"Station initializing"});
  assert.equal(pending.children[0].props.left,"Vehicles available");assert.equal(pending.children[2].props.right,"Station initializing");
});


test("aggregate parking hides only for a selected City Bikes station",async()=>{
  const code=await fs.readFile(new URL("./CityBikes.mjs",import.meta.url),"utf8");let selected=false;
  const createElement=(type,props,...children)=>({type,props:props||{},children});
  const api={bindValue:(group,name,initial)=>{assert.equal(group,"CityBikes");assert.ok(["messages", "stationParkingSplit", "distributionVehicleStates"].includes(name));return {name};},useValue:binding=>binding.name==="stationParkingSplit"?selected:"{}"};
  const context=vm.createContext({console,window:{React:{createElement},"cs2/api":api}});
  const mod=new vm.SourceTextModule(code,{context});await mod.link(()=>{});await mod.evaluate();
  const native=()=>{};let components={"Game.UI.InGame.ParkingSection":native};
  mod.namespace.default({get:(path,name)=>name,extend:(path,name,apply)=>{if(name==="selectedInfoSectionComponents")components=apply(components);}});
  const render=components["Game.UI.InGame.ParkingSection"];
  assert.equal(render({capacity:10}).type,native); // normal parking building
  selected=true;assert.equal(render({capacity:452}),null); // selected shared station
  selected=false;assert.equal(render({capacity:50}).type,native); // later selection restores native section
});


test("native vehicle row uses verified City Bikes service state and preserves vehicle link data",async()=>{
  const code=await fs.readFile(new URL("./CityBikes.mjs",import.meta.url),"utf8");
  const createElement=(type,props,...children)=>({type,props:props||{},children});
  const bindings={stationParkingSplit:false,distributionVehicleStates:'{"123:4":"CityBikesDelivering"}'};
  const api={bindValue:(group,name)=>({name}),useValue:binding=>bindings[binding.name]};
  const context=vm.createContext({console,window:{React:{createElement},"cs2/api":api}});
  const mod=new vm.SourceTextModule(code,{context});await mod.link(()=>{});await mod.evaluate();
  const native=()=>{};let render;
  mod.namespace.default({get:(path,name)=>name,extend:(path,name,apply)=>{
    if(name==="VehicleItem")render=apply(native);
    else apply({});
  }});
  assert.equal(typeof render,"function");
  const entity={index:123,version:4},name={name:"City Bikes Distribution Van"};
  const vehicle={entity,name,stateKey:"Unknown",vehicleKey:"Vehicle"};
  const view=render({vehicle,extra:"keep"});
  assert.equal(view.type,native);assert.equal(view.props.vehicle.stateKey,"CityBikesDelivering");
  assert.equal(view.props.vehicle.entity,entity);assert.equal(view.props.vehicle.name,name);assert.equal(view.props.extra,"keep");
  assert.equal(vehicle.stateKey,"Unknown");
  const unrelated={...vehicle,entity:{index:555,version:4},stateKey:"EnRoute"};
  assert.equal(render({vehicle:unrelated}).props.vehicle,unrelated);
  bindings.distributionVehicleStates='{"123:5":"CityBikesCollecting"}';
  assert.equal(render({vehicle}).props.vehicle,vehicle,"A reused entity index with another version cannot claim this status");
  bindings.distributionVehicleStates="invalid";
  assert.equal(render({vehicle}).props.vehicle,vehicle,"A malformed binding must not break the native row");
});

test("shared private vehicles show the fleet owner and keep driver and destination links", async () => {
  const code = await fs.readFile(new URL("./CityBikes.mjs", import.meta.url), "utf8");
  const createElement = (type, props, ...children) => ({type, props: props || {}, children});
  let sections = [];
  const api = {
    bindValue: (group, name) => ({group, name}),
    useValue(binding) {
      assert.deepEqual(binding, {group: "selectedInfo", name: "middleSections"});
      return sections;
    }
  };
  let selected;
  const selectedInfo = {
    middleSections$: {group: "selectedInfo", name: "middleSections"},
    selectEntity: entity => { selected = entity; },
    useGeneratedTooltipParagraphs: () => "Vehicle tooltip"
  };
  const context = vm.createContext({console, window: {React: {createElement}, "cs2/api": api, "cs2/bindings": {selectedInfo}}});
  const mod = new vm.SourceTextModule(code, {context});
  await mod.link(() => {});
  await mod.evaluate();
  const privateType = "Game.UI.InGame.PrivateVehicleSection";
  let components = {[privateType]: "NativePrivateVehicle"};
  const labels = Object.fromEntries(["OWNED_BY", "DESTINATION", "DRIVER", "PRIVATE_VEHICLE_TITLE", "VEHICLE_STATES"].map(key => [key, key]));
  mod.namespace.default({
    get(path, name) {
      if (name === "Loc") return {SelectedInfoPanel: labels};
      return name;
    },
    extend(path, name, apply) {
      if (name === "selectedInfoSectionComponents") components = apply(components);
    }
  });
  const render = components[privateType];
  const props = {owner: {entity: {index: 1}}, nextStop: {}, keeper: null, stateKey: "Parked", vehicleKey: "Bicycle"};
  assert.equal(render(props).type, "NativePrivateVehicle");
  sections = [null, {__Type: "Bikeshareprototype.SharedRentalSection"}];
  const parked = render(props);
  const section = parked.type(parked.props);
  const [header, owner, destination, driver] = section.children[0].children;
  assert.equal(header.props.right.props.hash, "Parked");
  assert.equal(owner.props.left.type, "OWNED_BY");
  assert.equal(owner.props.right, "City Bikes");
  assert.equal(owner.props.link, undefined);
  assert.ok(!destination && !driver);
  const trip = {...props, nextStop: {entity: {index: 2}, name: "Stop"}, keeper: "Rider", keeperEntity: {index: 3}};
  const active = render(trip);
  const rows = active.type(active.props).children[0].children;
  for (const [row, entity, name] of [[rows[2], trip.nextStop.entity, "Stop"], [rows[3], trip.keeperEntity, "Rider"]]) {
    assert.equal(row.props.link.children[0].props.value, name);
    row.props.link.props.onSelect();
    assert.equal(selected, entity);
  }
  sections = [{__Type: "Game.UI.InGame.PassengersSection"}];
  assert.equal(render(trip).type, "NativePrivateVehicle");
});
test("City Bikes toolbar opens a dedicated panel with fare, real history and operating figures", async () => {
  const code = await fs.readFile(new URL("./CityBikes.mjs", import.meta.url), "utf8");
  const createElement = (type, props, ...children) => ({type, props: props || {}, children});
  const bindings = {panelVisible: false, dashboard: null, fleetStatus: null};
  const moneyUnit = Symbol("native money");
  const calls = [];
  const api = {
    bindValue: (group, name, initial) => ({group, name, initial}),
    useValue({group, name, initial}) {
      assert.equal(group, "CityBikes");
      return bindings[name] ?? initial;
    },
    trigger: (...args) => calls.push(args)
  };
  const ui = {Button: "Button", Panel: "Panel", Tooltip: "Tooltip"};
  const context = vm.createContext({console, window: {
    React: {createElement, useState: init => [init, value => { selectedFare = value; }]},
    "cs2/api": api, "cs2/ui": ui
  }});
  const mod = new vm.SourceTextModule(code, {context});
  await mod.link(() => {});
  await mod.evaluate();

  const slots = {};
  mod.namespace.default({
    get(path, name) {
      if (name === "Unit") return {Money: moneyUnit};
      if (name === "focusEntity") return entity => calls.push(["camera", "focusEntity", entity]);
      if (name === "useNumberFormat") return unit => {
        assert.equal(unit, moneyUnit);
        return value => "¢" + value;
      };
      return name;
    },
    extend: () => {},
    append: (slot, component) => { slots[slot] = component; }
  });
  assert.equal(typeof slots.GameTopLeft, "function");
  assert.equal(typeof slots.Game, "function");
  assert.equal(slots.Game(), null);

  function collect(element, predicate) {
    if (element == null || element === false) return [];
    const current = predicate(element) ? [element] : [];
    return current.concat(...(element.children || []).map(child => collect(child, predicate)));
  }
  const toolbar = slots.GameTopLeft();
  const toolbarButton = collect(toolbar, node => node.type === "Button")[0];
  assert.equal(toolbarButton.props.variant, "floating");
  toolbarButton.props.onSelect();
  assert.deepEqual(calls.pop(), ["CityBikes", "setPanelVisible", true]);

  bindings.panelVisible = true;
  const dashboard = slots.Game();
  assert.equal(typeof dashboard.type, "function");
  let selectedFare = null;
  const render = () => dashboard.type(dashboard.props);
  const labels = view => collect(view, node => typeof node === "string").join(" ");
  assert.match(labels(render()), /Waiting for city data/);

  bindings.dashboard = {
    fare: 20, maxFare: 100, unlimitedMoney: true,
    history: {
      lastDay: {pickups: 7, revenue: 100, coveredHours: 5},
      lastWeek: {pickups: 7, revenue: 100, coveredHours: 5},
      hourly: [{hour: 5, pickups: 3, revenue: 20}, {hour: 6, pickups: 4, revenue: 80}]
    },
    monthToDate: {month: 0, pickups: 8, rentalIncome: 120, fleetMaintenance: 30, stationUpkeep: 150, net: -60},
    lastCompleteMonth: {month: -1, pickups: 10, rentalIncome: 100, fleetMaintenance: 10, stationUpkeep: 120, net: -30, suggestedFare: 13}
  };
  bindings.fleetStatus = {vanAvailable: true, total: 100, rented: 28, available: 72, stationCount: 4,
    emptyStations: [
      {entity: {index: 1, version: 1}, name: "Cedar Street", address: "12 East Road"},
      {entity: {index: 2, version: 4}, name: "Market Square"}
    ]};
  const view = render();
  assert.equal(view.type, "Panel");
  view.props.onClose();
  assert.deepEqual(calls.pop(), ["CityBikes", "setPanelVisible", false]);
  const pane = collect(view, node => typeof node.type === "function");
  assert.equal(pane.length, 4);
  assert.doesNotMatch(code, /prepareRemoval|Prepare for uninstall/);
  const cleanup = () => {
    const controls = collect(render(), node => typeof node.type === "function");
    assert.equal(controls.length, 1);
    return controls[0].type(controls[0].props);
  };
  bindings.removal = "Draining";
  bindings.remaining = 12;
  assert.match(labels(cleanup()), /reservations remaining 12/);
  assert.doesNotMatch(labels(cleanup()), /disable City Bikes/);
  bindings.removal = "Blocked";
  assert.match(labels(cleanup()), /reload your backup/);
  bindings.removal = "Ready";
  assert.match(labels(cleanup()), /Save under a new name/);
  bindings.removal = "Idle";
  const sections = pane.map(node => node.type(node.props));
  const fare = sections.find(section => /Rental fare/.test(labels(section)));
  const input = collect(fare, node => node.type === "TextInput")[0];
  assert.equal(input.props.value, "20");
  assert.match(labels(fare), /Applies to new bike and scooter offers/);
  assert.doesNotMatch(labels(fare), /rentals are free/i);
  assert.match(labels(fare), /¢/);
  input.props.onChange({target: {value: "0"}});
  assert.equal(selectedFare, "0");
  const invalidFare = pane[0].type({...pane[0].props, draftFare: "101"});
  assert.equal(collect(invalidFare, node => node.type === "Button")[0].props.disabled, true);
  const changedFare = {...pane[0].props, draftFare: "0"};
  const freeView = pane[0].type(changedFare);
  assert.match(labels(freeView), /Free/);
  const apply = collect(freeView, node => node.type === "Button" && labels(node) === "Apply fare")[0];
  assert.equal(apply.props.disabled, false);
  apply.props.onSelect();
  assert.deepEqual(calls.pop(), ["CityBikes", "setFare", 0]);

  const allText = sections.map(labels).join(" ");
  const charts = sections.flatMap(section => collect(section, node => node.type === "svg"));
  assert.equal(charts.length, 2);
  assert.deepEqual(charts.map(chart => collect(chart, node => node.type === "rect").map(bar => bar.props.height)),
    [[37.5, 50], [12.5, 50]]);
  assert.equal(view.props.header, "City Bikes");
  assert.match(allText, /Rentals.*Income.*Last 24 hours.*Last 7 days/);
  assert.match(allText, /5 hours tracked/);
  assert.match(allText, /Operating budget.*Month to date.*Subsidy/);
  assert.match(allText, /Last complete month.*Subsidy/);
  assert.match(allText, /Hourly peak ¢80/);
  assert.match(allText, /Estimated break-even.*¢13 per ride/);

  const fleet = pane.find(node => /Fleet status/.test(labels(node.type(node.props))));
  const fleetCard = fleet.type(fleet.props);
  assert.match(labels(fleetCard), /Total vehicles\s+100\s+Rented\s+28\s+Available\s+72/);
  const follow = collect(fleetCard, node => node.type === "Button" && labels(node) === "Follow a delivery vehicle")[0];
  follow.props.onSelect();
  assert.deepEqual(calls.pop(), ["CityBikes", "followVan"]);
  const idle = fleet.type({fleet: {...fleet.props.fleet, vanAvailable: false}});
  assert.match(labels(idle), /No active delivery vehicles/);
  assert.doesNotMatch(labels(idle), /Follow a delivery vehicle/);
  const accordion = collect(fleetCard, node => node.type === "InfoSectionFoldout")[0];
  assert.equal(accordion.props.header, "2 of 4 stations empty");
  assert.equal(collect(fleetCard, node => node.type === "Scrollable").length, 0);
  assert.equal(collect(view, node => node.type === "Scrollable").length, 1);
  assert.match(labels(accordion), /Cedar Street.*12 East Road.*Market Square/);
  const station = collect(accordion, node => node.type === "Button" && labels(node).includes("Market Square"))[0];
  station.props.onSelect();
  assert.deepEqual(calls.splice(0), [
    ["CityBikes", "setPanelVisible", false],
    ["selectedInfo", "selectEntity", {index: 2, version: 4}]
  ]);
  bindings.fleetStatus = {...bindings.fleetStatus, emptyStations: []};
  const noEmptyFleet = collect(render(), node => typeof node.type === "function")
    .map(node => node.type(node.props)).find(section => /Fleet status/.test(labels(section)));
  assert.match(labels(noEmptyFleet), /0 of 4 stations empty/);
  assert.equal(collect(noEmptyFleet, node => node.type === "InfoSectionFoldout").length, 0);

  const budget = sections.find(section => /Operating budget/.test(labels(section)));
  const budgetLines = collect(budget, node => node.props?.style?.display === "flex");
  const amounts = budgetLines.filter(node => collect(node, child => child.type === "NumberField").length === 4);
  const notes = budgetLines.filter(node => labels(node).includes("Subsidy"));
  assert.equal(amounts.length, 2);
  assert.equal(notes.length, 2);
  for (const line of notes) {
    assert.equal(collect(line, node => node.type === "NumberField").length, 0);
    assert.equal(line.children.at(-1).props.style.textAlign, "center");
  }
  const money = sections.flatMap(section => collect(section, node => node.type === "NumberField"))
    .map(node => node.props.value);
  assert.deepEqual(money, [100, 100, 120, -30, -150, -60, 100, -10, -120, -30]);
});

test("native City Bikes budget rows count fares and upkeep exactly once", async () => {
  const code = await fs.readFile(new URL("./CityBikes.mjs", import.meta.url), "utf8");
  const createElement = (type, props, ...children) => ({
    type, props: {...props, ...(children.length ? {children: children.length === 1 ? children[0] : children} : {})}
  });
  const react = {
    createElement, isValidElement: value => !!value?.props && !!value?.type,
    cloneElement: (element, props) => createElement(element.type, {...element.props, ...props})
  };
  let rates = {rentals: 80, fleet: 25, stations: 120};
  const api = {bindValue: (group, name) => name, useValue: binding => binding === "budgetRates" ? rates : null};
  const mod = new vm.SourceTextModule(code, {context: vm.createContext({console, window:{React: react, "cs2/api": api}})});
  await mod.link(() => {});
  await mod.evaluate();
  const BudgetSection = {};
  const BudgetItemDetail = () => {};
  const NumberField = () => {};
  const BudgetChart = () => createElement("div", {}, createElement("Chart", {data: {datasets: [
    {label:"ServiceFees", stack:"income", data:[300]},
    {label:"ServiceUpkeeps", stack:"expenses", data:[500]},
    {label:"Taxes", stack:"income", data:[600]}
  ]}}));
  const fees = {id:"ServiceFees", sources:[{id:"FeePublicTransport", index:0}]};
  const upkeep = {id:"ServiceUpkeeps", sources:[{id:"ServiceUpkeep", index:0}]};
  const expenses = [-500];
  const page = () => createElement("main", {},
    createElement(BudgetChart, {}),
    createElement(BudgetSection, {items:[fees], values:[300], total:900}),
    createElement(BudgetSection, {items:[upkeep], values:expenses, total:-700}),
    createElement(NumberField, {importance:"primary", value:200}),
    createElement(BudgetItemDetail, {item:upkeep, values:expenses}));
  const components = {BudgetChart, BudgetSection, BudgetItemDetail, NumberField};
  let patched;
  mod.namespace.default({
    get: (path, name) => components[name] || name,
    extend: (path, name, extend) => { if (name === "BudgetPage") patched = extend(page); }
  });
  assert.equal(typeof patched, "function");
  const [chart, income, expense, balance, detail] = patched({}).props.children;
  assert.equal(income.props.total, 980);
  assert.equal(income.props.items[0].sources[1].id, "CityBikesRentalFees");
  assert.deepEqual(Array.from(income.props.values), [300, 80]);
  assert.equal(expense.props.total, -725);
  assert.deepEqual(Array.from(expense.props.values), [-380, -120, -25]);
  assert.deepEqual(Array.from(expense.props.items[0].sources, source => source.id),
    ["ServiceUpkeep", "CityBikesStationUpkeep", "CityBikesFleetUpkeep"]);
  assert.equal(balance.props.value, 255);
  assert.deepEqual(Array.from(detail.props.values), [-380, -120, -25]);
  assert.deepEqual(Array.from(chart.type(chart.props).props.children.props.data.datasets, dataset => dataset.data[0]),
    [380, 525, 600]);
  assert.deepEqual(expenses, [-500]);
  assert.equal(fees.sources.length, 1);
  assert.equal(upkeep.sources.length, 1);
  rates = {rentals:0, fleet:25, stations:900};
  const limited = patched({}).props.children[2].props;
  assert.deepEqual(Array.from(limited.values), [0, -500, -25]);
  assert.equal(limited.total, -725, "Station attribution does not increase total expenses");

  rates = null;
  assert.deepEqual(Array.from(patched({}).props.children[2].props.values), expenses);
});
