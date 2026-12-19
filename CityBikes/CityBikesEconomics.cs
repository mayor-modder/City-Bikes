using System;
using Colossal.Serialization.Entities;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Common;
using Game.Economy;
using Game.Simulation;
using Unity.Entities;
using Mathf = UnityEngine.Mathf;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private BikeshareEconomy _economy = new BikeshareEconomy();
    private CitySystem _economyCity = null!;
    private TimeSystem _economyTime = null!;
    private EntityQuery _economyTimeData;
    private uint _economyFrame;
    private uint _nextEconomyRateFrame;
    private long _economyCalendarTime = -1;
    private long _stationUpkeepPerMonth;
    private long _maintenanceDue;

    private void InitializeEconomy()
    {
        _economyCity = World.GetOrCreateSystemManaged<CitySystem>();
        _economyTime = World.GetOrCreateSystemManaged<TimeSystem>();
        _economyTimeData = GetEntityQuery(ComponentType.ReadOnly<TimeData>());
    }

    private void ResetEconomy()
    {
        _economy = new BikeshareEconomy();
        ResetRentalHistory();
        _economyFrame = _nextEconomyRateFrame = 0;
        _economyCalendarTime = -1;
        _stationUpkeepPerMonth = _maintenanceDue = 0;

    }

    private void TickEconomy(uint frame)
    {
        if (_economyCalendarTime < 0 && _economyTimeData.IsEmptyIgnoreFilter) return;
        TickRentalHistory(frame);
        var daysPerYear = Math.Max(1, _economyTime.daysPerYear);
        if (_economyCalendarTime < 0)
        {
            var start = _economyTimeData.GetSingleton<TimeData>();
            var nativeTicks = (long)frame - start.m_FirstFrame +
                Mathf.RoundToInt(start.TimeOffset * TimeSystem.kTicksPerDay) +
                (long)start.m_StartingMonth * TimeSystem.kTicksPerDay;
            _economyCalendarTime = (long)start.m_StartingYear * 12 * BikeshareEconomy.UnitsPerMonth +
                nativeTicks * 12 / daysPerYear;
            if (_economyCalendarTime < 0) return;
        }
        else if (frame >= _economyFrame)
        {
            // Accrue elapsed simulation frames. Changes to the visible clock do not bill the city.
            _economyCalendarTime += (long)frame * 12 / daysPerYear - (long)_economyFrame * 12 / daysPerYear;
        }
        _economyFrame = frame;

        var refreshBudget = frame >= _nextEconomyRateFrame;
        if (refreshBudget)
        {
            _stationUpkeepPerMonth = NativeStationUpkeepPerMonth() * daysPerYear / 12;
            _nextEconomyRateFrame = frame + 1024;
        }
        var accrued = _economy.Advance(_economyCalendarTime, MaintainedFleetCount(), _stationUpkeepPerMonth);
        if (TryGetTreasury(out var city, out var treasury))
        {
            if (treasury.m_Unlimited)
            {
                _maintenanceDue = 0;
            }
            else
            {
                _maintenanceDue += accrued;
                var room = (long)treasury.money + PlayerMoney.kMaxMoney;
                var paid = (int)Math.Min(Math.Min(room, _maintenanceDue), int.MaxValue);
                if (paid > 0)
                {
                    treasury.Subtract(paid);
                    EntityManager.SetComponentData(city, treasury);
                    _maintenanceDue -= paid;
                }
            }
        }
        else
        {
            _maintenanceDue += accrued;
        }

    }

    private long MaintainedFleetCount()
    {
        long fleet = 0;
        foreach (var station in _stations.Values)
        {
            if (IsOperatingStation(station.Building))
                fleet += station.Inventory.FleetSize;
            else
                // Closing the station retires storage. Its deployed and recoverable credits remain in service.
                fleet += station.Inventory.FleetSize - station.Inventory.Stored;
        }
        return fleet;
    }

    private bool IsOperatingStation(Entity building) =>
        Live(building) && EntityManager.HasComponent<Building>(building) &&
        !EntityManager.HasComponent<Destroyed>(building) && !EntityManager.HasComponent<Abandoned>(building);

    private int EffectiveFare()
    {
        if (_economy.Fare == 0) return 0;
        return TryGetTreasury(out _, out var treasury) && treasury.m_Unlimited ? 0 : _economy.Fare;
    }

    private bool CanQuoteFare(Entity household, int fare)
    {
        if (fare == 0) return true;
        return TryGetTreasury(out _, out var treasury) && !treasury.m_Unlimited &&
            treasury.money <= PlayerMoney.kMaxMoney - fare && HasFareFunds(household, fare);
    }

    private bool HasFareFunds(Entity household, int fare) =>
        Live(household) && EntityManager.HasBuffer<Resources>(household) &&
        EconomyUtils.GetResources(Resource.Money, EntityManager.GetBuffer<Resources>(household, true)) >= fare;

    private bool TryGetTreasury(out Entity city, out PlayerMoney treasury)
    {
        city = _economyCity.City;
        if (city != Entity.Null && EntityManager.HasComponent<PlayerMoney>(city))
        {
            treasury = EntityManager.GetComponentData<PlayerMoney>(city);
            return true;
        }
        treasury = default;
        return false;
    }

    private void SettleRentalFare(ProviderLease lease)
    {
        if (lease.FarePayment >= 0) return;
        var fare = lease.FareQuote;
        var received = 0;
        if (fare > 0 && lease.FareRouteApproved && TryGetTreasury(out var city, out var treasury) && !treasury.m_Unlimited &&
            treasury.money <= PlayerMoney.kMaxMoney - fare &&
            Live(lease.Citizen) && EntityManager.HasComponent<HouseholdMember>(lease.Citizen) &&
            EntityManager.GetComponentData<HouseholdMember>(lease.Citizen).m_Household == lease.FareHousehold &&
            HasFareFunds(lease.FareHousehold, fare))
        {
            var resources = EntityManager.GetBuffer<Resources>(lease.FareHousehold);
            var balance = EconomyUtils.GetResources(Resource.Money, resources);
            EconomyUtils.SetResources(Resource.Money, resources, balance - fare);
            treasury.Add(fare);
            EntityManager.SetComponentData(city, treasury);
            received = fare;
        }
        lease.FarePayment = received;
        if (_economy.Open.Month >= 0) _economy.RecordPickup(received);
        if (!_rentalHistory.Started) TickRentalHistory(lease.BoardFrame);
        _rentalHistory.RecordPickup(received);
    }

    internal (long Rentals, long Fleet, long Stations)? NativeBudgetRates()
    {
        if (_economyCalendarTime < 0) return null;
        if (HasUnlimitedRentalMoney) return (0L, 0L, _stationUpkeepPerMonth);
        var recent = _rentalHistory.Read().LastDay;
        var monthTicks = (decimal)BikeshareRentalHistory.TicksPerDay * Math.Max(1, _economyTime.daysPerYear) / 12;
        // A new history needs an hour of receipts before projecting a monthly rate.
        var rentals = recent.TrackedTicks < BikeshareRentalHistory.TicksPerDay / 24 ? 0L :
            (long)Math.Min(int.MaxValue, Math.Round(recent.Revenue * monthTicks / recent.TrackedTicks));
        return (rentals, _economy.MonthlyFleetMaintenance, _stationUpkeepPerMonth);
    }

    private void SerializeEconomy<TWriter>(TWriter writer) where TWriter : IWriter
    {
        var saved = _economy.Snapshot();
        writer.Write(saved.Fare);
        writer.Write(saved.LastTime);
        writer.Write(saved.SampledFleet);
        writer.Write(saved.SampledStationUpkeep);
        writer.Write(saved.FleetRemainder);
        writer.Write(saved.UpkeepRemainder);
        writer.Write(saved.OpenStartedAtBoundary);
        WriteOperatingMonth(writer, saved.Open);
        writer.Write(saved.LastComplete.HasValue);
        if (saved.LastComplete is BikeshareEconomyMonth last) WriteOperatingMonth(writer, last);
        writer.Write(_economyFrame);
        writer.Write(_maintenanceDue);
    }

    private void DeserializeEconomy<TReader>(TReader reader) where TReader : IReader
    {
        var saved = new BikeshareEconomySnapshot();
        reader.Read(out saved.Fare);
        reader.Read(out saved.LastTime);
        reader.Read(out saved.SampledFleet);
        reader.Read(out saved.SampledStationUpkeep);
        reader.Read(out saved.FleetRemainder);
        reader.Read(out saved.UpkeepRemainder);
        reader.Read(out saved.OpenStartedAtBoundary);
        saved.Open = ReadOperatingMonth(reader);
        reader.Read(out bool hasLastMonth);
        if (hasLastMonth) saved.LastComplete = ReadOperatingMonth(reader);
        reader.Read(out _economyFrame);
        reader.Read(out _maintenanceDue);
        if (_maintenanceDue < 0) throw new InvalidOperationException("Invalid saved City Bikes maintenance charges.");
        _economyCalendarTime = saved.LastTime;
        _economy = BikeshareEconomy.Restore(saved);
    }

    private static void WriteOperatingMonth<TWriter>(TWriter writer, BikeshareEconomyMonth month) where TWriter : IWriter
    {
        writer.Write(month.Month);
        writer.Write(month.Rides);
        writer.Write(month.Revenue);
        writer.Write(month.FleetMaintenance);
        writer.Write(month.StationUpkeep);
    }

    private static BikeshareEconomyMonth ReadOperatingMonth<TReader>(TReader reader) where TReader : IReader
    {
        reader.Read(out long month);
        reader.Read(out long rides);
        reader.Read(out long revenue);
        reader.Read(out long maintenance);
        reader.Read(out long upkeep);
        return new BikeshareEconomyMonth(month, rides, revenue, maintenance, upkeep);
    }
}
