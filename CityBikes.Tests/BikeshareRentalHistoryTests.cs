using System;
using Bikeshareprototype;

internal static class BikeshareRentalHistoryTests
{
    public static void Run(Action<bool, string> check)
    {
        const long day = 262144;
        const long hour = (day + 23) / 24;
        var station = new StationRentalHistory();
        check(station.Total(42) == 0, "No inferred pickups for legacy stations");
        station.Record(42);
        station.Record(42);
        station.Record(65);
        check(station.Total(65) == 3 && station.Total(66) == 1, "Station totals expire after 24 hourly buckets");
        var restoredStation = new StationRentalHistory();
        foreach (var bucket in station.Snapshot(65)) restoredStation.Restore(bucket.Hour, bucket.Count);
        restoredStation.Record(66);
        check(restoredStation.Total(66) == 2 && restoredStation.Total(90) == 0, "Restored slots roll over and expire without new pickups");
        var history = new BikeshareRentalHistory();
        var view = history.Read();
        check(!view.Started && view.Hourly.Length == 0, "New or legacy saves have no invented rental history");
        check(view.LastDay.Pickups == 0 && view.LastWeek.TrackedTicks == 0, "Untracked windows report no activity");

        history.Observe(hour - 10);
        var initialRevision = history.Revision;
        history.RecordPickup(17);
        history.RecordPickup(0);
        check(history.Revision != initialRevision, "A paid or free pickup invalidates the published rental history");
        history.Observe(hour - 1);
        view = history.Read();
        check(view.Started && view.Hourly.Length == 1 && view.Hourly[0].Hour == 0 &&
            view.LastDay.Pickups == 2 && view.LastWeek.Revenue == 17 && view.LastDay.TrackedTicks == 9,
            "The current hour includes free rentals and accrued paid revenue from the first tracked tick");

        var firstHourRevision = history.Revision;
        history.Observe(hour);
        view = history.Read();
        check(view.Hourly.Length == 2 && view.Hourly[1].Hour == 1 && view.Hourly[1].Pickups == 0 &&
            history.Revision != firstHourRevision, "The first frame of each hour exposes a new zero-activity bucket");
        var secondHourRevision = history.Revision;
        history.Observe(hour + 1);
        history.Observe(0);
        check(history.Revision == secondHourRevision && history.Read().LastDay.TrackedTicks == 11,
            "Repeated or backward observation cannot reset history or publish a new hour");

        history.RecordPickup(3);
        history.Observe(day);
        view = history.Read();
        check(view.Hourly.Length == 24 && view.Hourly[0].Hour == 1 && view.Hourly[23].Hour == 24 &&
            view.LastDay.Pickups == 1 && view.LastDay.Revenue == 3 && view.LastWeek.Pickups == 3,
            "The 24 periods include the partial current hour while the weekly aggregate retains older activity");

        var saved = history.Snapshot();
        var restored = new BikeshareRentalHistory();
        var beforeRestoreRevision = restored.Revision;
        restored.Restore(saved);
        history.RecordPickup(80);
        view = restored.Read();
        check(restored.Revision != beforeRestoreRevision && view.LastWeek.Pickups == 3 &&
            view.LastWeek.Revenue == 20 && view.LastWeek.TrackedTicks == day - (hour - 10),
            "Loading restores the observed range and paid versus free totals exactly once");

        restored.Observe(7 * day);
        view = restored.Read();
        check(view.LastWeek.Pickups == 1 && view.LastWeek.Revenue == 3 &&
            view.LastWeek.TrackedTicks == 7 * day - hour,
            "At the weekly boundary the oldest hour expires while the next hour survives");
        restored.RecordPickup(4);
        restored.Observe(7 * day + hour);
        view = restored.Read();
        check(view.LastWeek.Pickups == 1 && view.LastWeek.Revenue == 4 && view.LastDay.Revenue == 4 &&
            restored.Snapshot().Buckets.Length == 1, "Wrapped slots never add old pickups to the latest period or save");

        restored.Observe(40 * day);
        check(restored.Read().LastWeek.Pickups == 0 && restored.Snapshot().Buckets.Length == 0,
            "Large time gaps invalidate old activity without retaining outdated snapshots");
        var beforeResetRevision = restored.Revision;
        restored.Reset();
        check(restored.Revision != beforeResetRevision && !restored.Read().Started,
            "Loading a different save immediately invalidates its former history");
    }
}
