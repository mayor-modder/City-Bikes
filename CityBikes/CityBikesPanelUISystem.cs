using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Colossal.Serialization.Entities;
using Colossal.UI.Binding;
using Game;
using Game.Buildings;
using Game.Rendering;
using Game.SceneFlow;
using Game.UI;
using Unity.Entities;

namespace Bikeshareprototype;

public sealed partial class CityBikesPanelUISystem : UISystemBase
{
    private const string Group = "CityBikes";
    private BikeshareProbeSystem _service = null!;
    private ValueBinding<string> _messages = null!;
    private ValueBinding<string> _removal = null!;
    private ValueBinding<int> _remaining = null!;
    private string? _language;
    private ValueBinding<bool> _visible = null!;
    private RawValueBinding _dashboard = null!;
    private RawValueBinding _budgetRates = null!;
    private RawValueBinding _fleetStatus = null!;
    private Entity _lastDeliveryVehicle;
    private bool _publishedDeliveryVehicleAvailable;
    private NameSystem _names = null!;
    private readonly List<Entity> _emptyStations = new();
    private readonly List<Entity> _publishedEmptyStations = new();
    private (long Total, long Rented, int StationCount)? _publishedFleet;
    private (long Rentals, long Fleet, long Stations)? _publishedBudgetRates;
    private BikeshareEconomyMonth? _publishedOpen, _publishedLast;
    private int _publishedFare;
    private bool _publishedUnlimited;
    private long _publishedHistoryRevision, _nextRefresh;

    public override GameMode gameMode => GameMode.Game;
    private static bool InGame => GameManager.instance.gameMode == GameMode.Game;

    protected override void OnCreate()
    {
        base.OnCreate();
        _service = World.GetOrCreateSystemManaged<BikeshareProbeSystem>();
        _names = World.GetOrCreateSystemManaged<NameSystem>();
        AddBinding(_messages = new ValueBinding<string>(Group, "messages", "{}"));
        AddBinding(_visible = new ValueBinding<bool>(Group, "panelVisible", false));
        AddBinding(_dashboard = new RawValueBinding(Group, "dashboard", WriteDashboard));
        AddBinding(_budgetRates = new RawValueBinding(Group, "budgetRates", WriteBudgetRates));
        AddBinding(_fleetStatus = new RawValueBinding(Group, "fleetStatus", WriteFleetStatus));
        AddBinding(new TriggerBinding<bool>(Group, "setPanelVisible", SetVisible));
        AddBinding(new TriggerBinding(Group, "followVan", FollowDeliveryVehicle));
        AddBinding(_removal = new ValueBinding<string>(Group, "removal", "Idle"));
        AddBinding(_remaining = new ValueBinding<int>(Group, "remaining", 0));
        AddBinding(new TriggerBinding<int>(Group, "setFare", SetFare));
    }

    protected override void OnGamePreload(Purpose purpose, GameMode mode)
    {
        base.OnGamePreload(purpose, mode);
        _visible.Update(false);
        _removal.Update("Idle");
        _remaining.Update(0);
        _nextRefresh = 0;
        _publishedBudgetRates = null;
        _publishedFleet = null;
        _lastDeliveryVehicle = Entity.Null;
        _publishedEmptyStations.Clear();
    }

    protected override void OnUpdate()
    {
        if (_messages.active)
        {
            var next = GameManager.instance.localizationManager.activeLocaleId;
            if (_language != next)
            {
                _messages.Update(CityBikesLocale.Panel(next));
                _language = next;
            }
        }
        if (!InGame || !_dashboard.active && !_budgetRates.active && !_fleetStatus.active) return;
        long now = Stopwatch.GetTimestamp();
        if (now < _nextRefresh) return;
        _nextRefresh = now + Stopwatch.Frequency / 4;
        if (_removal.active) _removal.Update(_service.Removal.ToString());
        if (_remaining.active) _remaining.Update(_service.Remaining);
        if (_budgetRates.active && _service.NativeBudgetRates() != _publishedBudgetRates) _budgetRates.Update();
        if (_fleetStatus.active &&
            (_service.ReadFleetStatus(_emptyStations) != _publishedFleet || !_emptyStations.SequenceEqual(_publishedEmptyStations) ||
             _publishedDeliveryVehicleAvailable != (NextDeliveryVehicle() != Entity.Null)))
            _fleetStatus.Update();
        if (!_dashboard.active) return;
        var (open, last) = _service.OperatingBudget();
        if (_service.RentalHistoryRevision != _publishedHistoryRevision ||
            _service.RentalFare != _publishedFare || _service.HasUnlimitedRentalMoney != _publishedUnlimited ||
            !SamePeriod(open, _publishedOpen) || !SamePeriod(last, _publishedLast))
            _dashboard.Update();
    }

    internal bool CanPrepareRemoval => InGame && _service.Removal == RemovalPhase.Idle;

    internal void PrepareRemoval()
    {
        if (!CanPrepareRemoval) return;
        _service.RequestRemoval();
        _removal.Update(_service.Removal.ToString());
        SetVisible(true);
    }

    private void SetVisible(bool open) => _visible.Update(open && InGame);

    private Entity NextDeliveryVehicle()
    {
        var transport = World.GetExistingSystemManaged<DistributionVanSystem>();
        if (transport == null) return Entity.Null;
        Entity first = Entity.Null;
        bool afterLast = false;
        foreach (var trip in transport.Trips)
        {
            // The trip stores the powered vehicle (van or tractor) in Van.
            if (trip.State >= 3 || !transport.OwnsVehicle(trip) ||
                !EntityManager.HasComponent<Game.Objects.Transform>(trip.Van)) continue;
            if (first == Entity.Null) first = trip.Van;
            if (afterLast) return trip.Van;
            afterLast = trip.Van == _lastDeliveryVehicle;
        }
        return first;
    }

    private void FollowDeliveryVehicle()
    {
        if (!InGame || !_visible.value) return;
        var vehicle = NextDeliveryVehicle();
        if (vehicle == Entity.Null) { _fleetStatus.Update(); return; }
        if (CityBikesBrandingSystem.FollowVehicle(World.GetOrCreateSystemManaged<CameraUpdateSystem>(), vehicle))
            _lastDeliveryVehicle = vehicle;
    }

    private void SetFare(int fare)
    {
        if (!InGame || !_visible.value || _service.Removal != RemovalPhase.Idle || fare < 0 || fare > BikeshareEconomy.MaxFare) return;
        if (fare == _service.RentalFare) return;
        _service.SetRentalFare(fare);
        if (_dashboard.active) _dashboard.Update();
    }

    private void WriteBudgetRates(IJsonWriter writer)
    {
        _publishedBudgetRates = InGame ? _service.NativeBudgetRates() : null;
        if (_publishedBudgetRates is not { } rates)
        {
            writer.WriteNull();
            return;
        }
        writer.MapBegin(3u);
        writer.Write("rentals");
        writer.Write(rates.Rentals);
        writer.Write("fleet");
        writer.Write(rates.Fleet);
        writer.Write("stations");
        writer.Write(rates.Stations);
        writer.MapEnd();
    }

    private void WriteFleetStatus(IJsonWriter writer)
    {
        if (!InGame)
        {
            writer.WriteNull();
            return;
        }

        var fleet = _service.ReadFleetStatus(_emptyStations);
        _publishedFleet = fleet;
        _publishedEmptyStations.Clear();
        _publishedEmptyStations.AddRange(_emptyStations);
        writer.MapBegin(6u);
        writer.Write("vanAvailable");
        writer.Write(_publishedDeliveryVehicleAvailable = NextDeliveryVehicle() != Entity.Null);
        writer.Write("total");
        writer.Write(fleet.Total);
        writer.Write("rented");
        writer.Write(fleet.Rented);
        writer.Write("available");
        writer.Write(fleet.Total - fleet.Rented);
        writer.Write("stationCount");
        writer.Write(fleet.StationCount);
        writer.Write("emptyStations");
        writer.ArrayBegin((uint)_emptyStations.Count);
        foreach (var station in _emptyStations)
        {
            BuildingUtils.GetAddress(EntityManager, station, out var road, out var streetNumber);
            writer.MapBegin(3u);
            writer.Write("entity");
            writer.Write(station);
            writer.Write("name");
            writer.Write(_names.GetRenderedLabelName(station));
            writer.Write("address");
            if (road == Entity.Null) writer.WriteNull();
            else
            {
                string street = _names.GetRenderedLabelName(road);
                writer.Write(streetNumber > 0 ? $"{streetNumber} {street}" : street);
            }
            writer.MapEnd();
        }
        writer.ArrayEnd();
        writer.MapEnd();
    }

    private void WriteDashboard(IJsonWriter writer)
    {
        if (!InGame)
        {
            writer.WriteNull();
            return;
        }

        // The raw binding publishes an initial snapshot on subscribe, even while paused.
        (_publishedOpen, _publishedLast) = _service.OperatingBudget();
        _publishedFare = _service.RentalFare;
        _publishedUnlimited = _service.HasUnlimitedRentalMoney;
        _publishedHistoryRevision = _service.RentalHistoryRevision;
        writer.MapBegin(6u);
        writer.Write("fare");
        writer.Write(_publishedFare);
        writer.Write("maxFare");
        writer.Write(BikeshareEconomy.MaxFare);
        writer.Write("unlimitedMoney");
        writer.Write(_publishedUnlimited);
        writer.Write("monthToDate");
        WriteMonth(writer, _publishedOpen);
        writer.Write("lastCompleteMonth");
        WriteMonth(writer, _publishedLast);
        writer.Write("history");
        WriteHistory(writer, _service.GetRentalHistory());
        writer.MapEnd();
    }

    private static bool SamePeriod(BikeshareEconomyMonth? left, BikeshareEconomyMonth? right) =>
        left?.Month == right?.Month && left?.Rides == right?.Rides && left?.Revenue == right?.Revenue &&
        left?.FleetMaintenance == right?.FleetMaintenance && left?.StationUpkeep == right?.StationUpkeep;

    private static void WriteMonth(IJsonWriter writer, BikeshareEconomyMonth? period)
    {
        if (period is not BikeshareEconomyMonth month)
        {
            writer.WriteNull();
            return;
        }

        writer.MapBegin(7u);
        writer.Write("month");
        writer.Write(month.Month);
        writer.Write("pickups");
        writer.Write(month.Rides);
        writer.Write("rentalIncome");
        writer.Write(month.Revenue);
        writer.Write("fleetMaintenance");
        writer.Write(month.FleetMaintenance);
        writer.Write("stationUpkeep");
        writer.Write(month.StationUpkeep);
        writer.Write("net");
        writer.Write(month.Net);
        writer.Write("suggestedFare");
        if (month.SuggestedFare is long fare) writer.Write(fare);
        else writer.WriteNull();
        writer.MapEnd();
    }

    private static void WriteHistory(IJsonWriter writer, RentalHistoryView history)
    {
        if (!history.Started)
        {
            writer.WriteNull();
            return;
        }

        writer.MapBegin(3u);
        writer.Write("lastDay");
        WriteRecentPeriod(writer, history.LastDay);
        writer.Write("lastWeek");
        WriteRecentPeriod(writer, history.LastWeek);
        writer.Write("hourly");
        writer.ArrayBegin((uint)history.Hourly.Length);
        foreach (var hour in history.Hourly)
        {
            writer.MapBegin(3u);
            writer.Write("hour");
            writer.Write(hour.Hour);
            writer.Write("pickups");
            writer.Write(hour.Pickups);
            writer.Write("revenue");
            writer.Write(hour.Revenue);
            writer.MapEnd();
        }
        writer.ArrayEnd();
        writer.MapEnd();
    }

    private static void WriteRecentPeriod(IJsonWriter writer, RentalHistoryPeriod period)
    {
        writer.MapBegin(4u);
        writer.Write("pickups");
        writer.Write(period.Pickups);
        writer.Write("revenue");
        writer.Write(period.Revenue);
        writer.Write("coveredHours");
        writer.Write(period.TrackedTicks * 24.0 / BikeshareRentalHistory.TicksPerDay);
        writer.Write("completeCoverage");
        writer.Write(period.CompleteCoverage);
        writer.MapEnd();
    }
}

public partial class BikeshareProbeSystem
{
    internal int RentalFare => _economy.Fare;
    internal bool HasUnlimitedRentalMoney => TryGetTreasury(out _, out var treasury) && treasury.m_Unlimited;

    internal void SetRentalFare(int fare) => _economy.Fare = fare;

    internal (long Total, long Rented, int StationCount) ReadFleetStatus(List<Entity> emptyStations)
    {
        long total = 0, rented = 0;
        int stationCount = 0;
        emptyStations.Clear();
        foreach (var station in _stations.Values)
        {
            var inventory = station.Inventory;
            int stored = inventory.Stored;
            bool operating = IsOperatingStation(station.Building);
            // Removed stations retain deployed credits. Their stored stock is retired.
            total += inventory.FleetSize - (operating ? 0 : stored);
            rented += inventory.Rented + inventory.Offered;
            if (!operating || !station.Ready || station.LegacyQuarantined) continue;

            stationCount++;
            if (stored == 0 && AvailableAt(station) == 0) emptyStations.Add(station.Building);
        }
        return (total, rented, stationCount);
    }

    internal (BikeshareEconomyMonth? Open, BikeshareEconomyMonth? Last) OperatingBudget()
    {
        var open = _economy.Open;
        return (open.Month >= 0 ? open : null, _economy.LastComplete);
    }
}
