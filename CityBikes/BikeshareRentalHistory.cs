using System;
using System.Collections.Generic;

namespace Bikeshareprototype;

internal sealed class BikeshareRentalHistory
{
    public const int TicksPerDay = 262144;
    private const int HoursPerDay = 24;
    private const int RetainedHours = 7 * HoursPerDay;

    private readonly RentalHistoryBucket[] _buckets = new RentalHistoryBucket[RetainedHours];
    private long _startTick = -1;
    private long _currentHour = -1;
    internal long CurrentHour => _currentHour;
    public long CurrentTick { get; private set; } = -1;
    public long Revision { get; private set; }
    public bool Started => CurrentTick >= 0;

    public void Observe(long tick)
    {
        if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
        if (tick <= CurrentTick) return;
        if (!Started) _startTick = tick;
        CurrentTick = tick;
        long hour = HourAt(tick);
        if (hour == _currentHour) return;
        _currentHour = hour;
        Revision++;
    }

    public void RecordPickup(int received)
    {
        if (!Started) throw new InvalidOperationException("Start the rental history clock before recording a pickup.");
        if (received < 0 || received > BikeshareEconomy.MaxFare) throw new ArgumentOutOfRangeException(nameof(received));
        int slot = Slot(_currentHour);
        var bucket = ReadHour(_currentHour);
        _buckets[slot] = new RentalHistoryBucket(_currentHour, checked(bucket.Pickups + 1), checked(bucket.Revenue + received));
        Revision++;
    }

    public RentalHistoryView Read()
    {
        if (!Started) return new RentalHistoryView(false, default, default, Array.Empty<RentalHistoryBucket>());
        long firstHour = FirstHour(HoursPerDay);
        var hourly = new RentalHistoryBucket[(int)(_currentHour - firstHour + 1)];
        long weekFirstHour = FirstHour(RetainedHours);
        long dayPickups = 0, dayRevenue = 0, weekPickups = 0, weekRevenue = 0;
        for (long hour = weekFirstHour; hour <= _currentHour; hour++)
        {
            var bucket = ReadHour(hour);
            weekPickups += bucket.Pickups;
            weekRevenue += bucket.Revenue;
            if (hour < firstHour) continue;
            hourly[(int)(hour - firstHour)] = bucket;
            dayPickups += bucket.Pickups;
            dayRevenue += bucket.Revenue;
        }
        return new RentalHistoryView(true,
            Period(dayPickups, dayRevenue, firstHour, HoursPerDay),
            Period(weekPickups, weekRevenue, weekFirstHour, RetainedHours), hourly);
    }

    public RentalHistorySnapshot Snapshot()
    {
        var buckets = new List<RentalHistoryBucket>();
        if (Started)
        {
            for (long hour = FirstHour(RetainedHours); hour <= _currentHour; hour++)
            {
                var bucket = ReadHour(hour);
                if (bucket.Pickups > 0) buckets.Add(bucket);
            }
        }
        return new RentalHistorySnapshot(_startTick, CurrentTick, buckets.ToArray());
    }

    public void Restore(RentalHistorySnapshot saved)
    {
        var buckets = saved.Buckets;
        if (buckets.Length > RetainedHours || saved.StartTick < -1 || saved.CurrentTick < saved.StartTick ||
            (saved.StartTick == -1 && (saved.CurrentTick != -1 || buckets.Length > 0)))
            throw new ArgumentException("Invalid saved City Bikes rental history.", nameof(saved));

        long nowHour = saved.CurrentTick >= 0 ? HourAt(saved.CurrentTick) : -1;
        long firstHour = saved.StartTick >= 0 ? Math.Max(HourAt(saved.StartTick), nowHour - RetainedHours + 1) : 0;
        long previousHour = firstHour - 1;
        long pickups = 0, revenue = 0;
        foreach (var bucket in buckets)
        {
            if (bucket.Hour <= previousHour || bucket.Hour > nowHour || bucket.Pickups <= 0 || bucket.Revenue < 0 ||
                (bucket.Revenue > 0 && (bucket.Revenue - 1) / BikeshareEconomy.MaxFare >= bucket.Pickups) ||
                long.MaxValue - pickups < bucket.Pickups || long.MaxValue - revenue < bucket.Revenue)
                throw new ArgumentException("Invalid saved City Bikes rental history bucket.", nameof(saved));
            previousHour = bucket.Hour;
            pickups += bucket.Pickups;
            revenue += bucket.Revenue;
        }

        Reset();
        _startTick = saved.StartTick;
        CurrentTick = saved.CurrentTick;
        _currentHour = nowHour;
        foreach (var bucket in buckets) _buckets[Slot(bucket.Hour)] = bucket;
    }

    public void Reset()
    {
        Array.Clear(_buckets, 0, _buckets.Length);
        _startTick = CurrentTick = _currentHour = -1;
        Revision++;
    }

    private static long HourAt(long tick) =>
        tick / TicksPerDay * HoursPerDay + tick % TicksPerDay * HoursPerDay / TicksPerDay;

    private static long HourStart(long hour) =>
        hour / HoursPerDay * TicksPerDay + (hour % HoursPerDay * TicksPerDay + HoursPerDay - 1) / HoursPerDay;

    private static int Slot(long hour) => (int)(hour % RetainedHours);

    private long FirstHour(int count) => Math.Max(HourAt(_startTick), _currentHour - count + 1);

    private RentalHistoryPeriod Period(long pickups, long revenue, long firstHour, int count)
    {
        long start = HourStart(firstHour);
        bool completeCoverage = _currentHour - firstHour + 1 == count && _startTick <= start;
        return new RentalHistoryPeriod(pickups, revenue, CurrentTick - Math.Max(_startTick, start), completeCoverage);
    }

    private RentalHistoryBucket ReadHour(long hour)
    {
        var bucket = _buckets[Slot(hour)];
        return bucket.Hour == hour ? bucket : new RentalHistoryBucket(hour, 0, 0);
    }
}

internal readonly struct RentalHistoryBucket
{
    public RentalHistoryBucket(long hour, long pickups, long revenue) =>
        (Hour, Pickups, Revenue) = (hour, pickups, revenue);

    public long Hour { get; }
    public long Pickups { get; }
    public long Revenue { get; }
}

internal readonly struct RentalHistoryPeriod
{
    public RentalHistoryPeriod(long pickups, long revenue, long trackedTicks, bool completeCoverage) =>
        (Pickups, Revenue, TrackedTicks, CompleteCoverage) = (pickups, revenue, trackedTicks, completeCoverage);

    public long Pickups { get; }
    public long Revenue { get; }
    public long TrackedTicks { get; }
    public bool CompleteCoverage { get; }
}

internal readonly struct RentalHistoryView
{
    public RentalHistoryView(bool started, RentalHistoryPeriod lastDay, RentalHistoryPeriod lastWeek, RentalHistoryBucket[] hourly) =>
        (Started, LastDay, LastWeek, Hourly) = (started, lastDay, lastWeek, hourly);

    public bool Started { get; }
    public RentalHistoryPeriod LastDay { get; }
    public RentalHistoryPeriod LastWeek { get; }
    public RentalHistoryBucket[] Hourly { get; }
}

internal readonly struct RentalHistorySnapshot
{
    public const int MaxBuckets = 168;

    public RentalHistorySnapshot(long startTick, long currentTick, RentalHistoryBucket[] buckets) =>
        (StartTick, CurrentTick, Buckets) = (startTick, currentTick, buckets);

    public long StartTick { get; }
    public long CurrentTick { get; }
    public RentalHistoryBucket[] Buckets { get; }
}

// Use the same hour boundaries as the city dashboard, without retaining individual rides.
internal sealed class StationRentalHistory
{
    public const int Hours = 24;
    private readonly (long Hour, int Count)[] _slots = new (long, int)[Hours];

    public void Record(long hour)
    {
        if (hour < 0) return;
        ref var slot = ref _slots[hour % Hours];
        slot = (hour, slot.Hour == hour ? checked(slot.Count + 1) : 1);
    }

    public long Total(long now)
    {
        long total = 0;
        foreach (var slot in _slots)
            if (slot.Hour <= now && slot.Hour > now - Hours) total += slot.Count;
        return total;
    }

    public IEnumerable<(long Hour, int Count)> Snapshot(long now)
    {
        foreach (var slot in _slots)
            if (slot.Count > 0 && slot.Hour <= now && slot.Hour > now - Hours) yield return slot;
    }

    public void Restore(long hour, int count)
    {
        if (hour < 0 || count <= 0 || _slots[hour % Hours].Count != 0)
            throw new InvalidOperationException("Invalid station rental bucket.");
        _slots[hour % Hours] = (hour, count);
    }
}
