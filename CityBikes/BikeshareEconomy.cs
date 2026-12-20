using System;

namespace Bikeshareprototype;

internal sealed class BikeshareEconomy
{
    public const int DefaultFare = 2;
    public const int MaxFare = 100;
    public const int MaintenancePerVehicle = 2;
    public const int UnitsPerMonth = 262144;
    private const long MaxMonthlyRate = (long.MaxValue - UnitsPerMonth + 1) / UnitsPerMonth;

    private int _fare = DefaultFare;
    private long _lastTime = -1;
    private long _sampledFleet, _sampledStationUpkeep;
    private long _fleetRemainder, _upkeepRemainder;
    private bool _openStartedAtBoundary;

    public int Fare
    {
        get => _fare;
        set
        {
            if (value < 0 || value > MaxFare) throw new ArgumentOutOfRangeException(nameof(value));
            _fare = value;
        }
    }

    public BikeshareEconomyMonth Open { get; private set; } = new BikeshareEconomyMonth(-1, 0, 0, 0, 0);
    public BikeshareEconomyMonth? LastComplete { get; private set; }
    public long MonthlyFleetMaintenance => _sampledFleet * MaintenancePerVehicle;

    // Rates observed at each sample apply until the next sample. Time uses a
    // continuous native calendar coordinate with the same units in every month.
    public long Advance(long time, long fleetVehicles, long stationUpkeepPerMonth)
    {
        if (time < 0) throw new ArgumentOutOfRangeException(nameof(time));
        if (fleetVehicles < 0 || fleetVehicles > MaxMonthlyRate / MaintenancePerVehicle)
            throw new ArgumentOutOfRangeException(nameof(fleetVehicles));
        if (stationUpkeepPerMonth < 0 || stationUpkeepPerMonth > MaxMonthlyRate)
            throw new ArgumentOutOfRangeException(nameof(stationUpkeepPerMonth));
        if (time < _lastTime) return 0;

        if (_lastTime < 0)
        {
            Open = new BikeshareEconomyMonth(time / UnitsPerMonth, 0, 0, 0, 0);
            _openStartedAtBoundary = time % UnitsPerMonth == 0;
            _lastTime = time;
        }

        long due = 0;
        while (_lastTime < time)
        {
            var untilBoundary = UnitsPerMonth - _lastTime % UnitsPerMonth;
            var elapsed = Math.Min(time - _lastTime, untilBoundary);
            var fleetUnits = _fleetRemainder + elapsed * _sampledFleet * MaintenancePerVehicle;
            var upkeepUnits = _upkeepRemainder + elapsed * _sampledStationUpkeep;
            var maintenance = fleetUnits / UnitsPerMonth;
            var stationUpkeep = upkeepUnits / UnitsPerMonth;

            due = checked(due + maintenance);
            Open = new BikeshareEconomyMonth(Open.Month, Open.Rides, Open.Revenue,
                checked(Open.FleetMaintenance + maintenance), checked(Open.StationUpkeep + stationUpkeep));
            _fleetRemainder = fleetUnits % UnitsPerMonth;
            _upkeepRemainder = upkeepUnits % UnitsPerMonth;
            _lastTime += elapsed;

            if (elapsed == untilBoundary)
            {
                if (_openStartedAtBoundary) LastComplete = Open;
                Open = new BikeshareEconomyMonth(_lastTime / UnitsPerMonth, 0, 0, 0, 0);
                _openStartedAtBoundary = true;
            }
        }

        _sampledFleet = fleetVehicles;
        _sampledStationUpkeep = stationUpkeepPerMonth;
        return due;
    }

    // Only the first verified pickup calls this method. The settled amount is
    // zero for a free rental or when an offered price could not be collected.
    public void RecordPickup(int received)
    {
        if (received < 0 || received > MaxFare) throw new ArgumentOutOfRangeException(nameof(received));
        if (_lastTime < 0) throw new InvalidOperationException("Start the economics calendar before recording a pickup.");
        Open = new BikeshareEconomyMonth(Open.Month, checked(Open.Rides + 1),
            checked(Open.Revenue + received), Open.FleetMaintenance, Open.StationUpkeep);
    }

    public BikeshareEconomySnapshot Snapshot() => new BikeshareEconomySnapshot
    {
        Fare = Fare,
        LastTime = _lastTime,
        SampledFleet = _sampledFleet,
        SampledStationUpkeep = _sampledStationUpkeep,
        FleetRemainder = _fleetRemainder,
        UpkeepRemainder = _upkeepRemainder,
        OpenStartedAtBoundary = _openStartedAtBoundary,
        Open = Open,
        LastComplete = LastComplete
    };

    public static BikeshareEconomy Restore(BikeshareEconomySnapshot saved)
    {
        if (saved.Fare < 0 || saved.Fare > MaxFare || saved.LastTime < -1 ||
            saved.SampledFleet < 0 || saved.SampledFleet > MaxMonthlyRate / MaintenancePerVehicle ||
            saved.SampledStationUpkeep < 0 || saved.SampledStationUpkeep > MaxMonthlyRate ||
            !ValidRemainder(saved.FleetRemainder) || !ValidRemainder(saved.UpkeepRemainder))
            throw new ArgumentException("Invalid saved City Bikes economics.");
        if (saved.LastTime == -1)
        {
            if (saved.Open.Month != -1 || saved.Open.Rides != 0 || saved.Open.Revenue != 0 ||
                saved.Open.FleetMaintenance != 0 || saved.Open.StationUpkeep != 0 ||
                saved.SampledFleet != 0 || saved.SampledStationUpkeep != 0 ||
                saved.FleetRemainder != 0 || saved.UpkeepRemainder != 0 ||
                saved.OpenStartedAtBoundary || saved.LastComplete.HasValue)
                throw new ArgumentException("Unexpected accrued economics before the calendar started.");
        }
        else if (saved.Open.Month != saved.LastTime / UnitsPerMonth || !ValidMonth(saved.Open) ||
            (saved.LastComplete is BikeshareEconomyMonth completed &&
                (!ValidMonth(completed) || completed.Month != saved.Open.Month - 1 || !saved.OpenStartedAtBoundary)))
        {
            throw new ArgumentException("Invalid saved City Bikes operating month.");
        }

        return new BikeshareEconomy
        {
            Fare = saved.Fare,
            _lastTime = saved.LastTime,
            _sampledFleet = saved.SampledFleet,
            _sampledStationUpkeep = saved.SampledStationUpkeep,
            _fleetRemainder = saved.FleetRemainder,
            _upkeepRemainder = saved.UpkeepRemainder,
            _openStartedAtBoundary = saved.OpenStartedAtBoundary,
            Open = saved.Open,
            LastComplete = saved.LastComplete
        };
    }

    private static bool ValidRemainder(long remainder) => remainder >= 0 && remainder < UnitsPerMonth;

    private static bool ValidMonth(BikeshareEconomyMonth month) =>
        month.Month >= 0 && month.Rides >= 0 && month.Revenue >= 0 &&
        (month.Revenue / MaxFare < month.Rides ||
            (month.Revenue / MaxFare == month.Rides && month.Revenue % MaxFare == 0)) &&
        month.FleetMaintenance >= 0 && month.StationUpkeep >= 0 &&
        month.FleetMaintenance <= long.MaxValue - month.StationUpkeep;
}

internal readonly struct BikeshareEconomyMonth
{
    public BikeshareEconomyMonth(long month, long rides, long revenue, long fleetMaintenance, long stationUpkeep)
    {
        Month = month;
        Rides = rides;
        Revenue = revenue;
        FleetMaintenance = fleetMaintenance;
        StationUpkeep = stationUpkeep;
    }

    public long Month { get; }
    public long Rides { get; }
    public long Revenue { get; }
    public long FleetMaintenance { get; }
    public long StationUpkeep { get; }
    public long OperatingCosts => FleetMaintenance + StationUpkeep;
    public long Net => Revenue - OperatingCosts;
    public long? SuggestedFare => Rides == 0 ? null : OperatingCosts / Rides + (OperatingCosts % Rides == 0 ? 0 : 1);
}

internal sealed class BikeshareEconomySnapshot
{
    public int Fare = BikeshareEconomy.DefaultFare;
    public long LastTime = -1;
    public long SampledFleet, SampledStationUpkeep;
    public long FleetRemainder, UpkeepRemainder;
    public bool OpenStartedAtBoundary;
    public BikeshareEconomyMonth Open = new BikeshareEconomyMonth(-1, 0, 0, 0, 0);
    public BikeshareEconomyMonth? LastComplete;
}
