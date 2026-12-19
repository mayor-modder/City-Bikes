using System;
using System.Collections.Generic;
using Bikeshareprototype;

internal static class ReturnScanScheduleTests
{
    public static void Run(Action<bool, string> check)
    {
        var schedule = new ReturnScanSchedule();
        var visits = new Dictionary<string, int>();
        for (int i = 0; i < 128; i++)
            schedule.Schedule("idle-" + i, 1);
        schedule.Schedule("rental", 0);
        for (int tick = 0; tick < 16; tick++)
        {
            bool sawRental = false;
            foreach (string id in schedule.Advance())
            {
                visits.TryGetValue(id, out int previous);
                visits[id] = previous + 1;
                sawRental |= id == "rental";
                schedule.Schedule(id, id == "rental" ? 0 : 1);
            }
            check(sawRental, "a one-tick home arrival is observable on any tick");
        }
        for (int i = 0; i < 128; i++)
            check(visits["idle-" + i] == 2, "each idle asset gets one check per eight ticks");

        schedule.Clear();
        for (int i = 0; i < 2048; i++) schedule.Schedule("held-" + i, 6, waitingForDock: true);
        schedule.Schedule("pending-return", 6);
        var heldVisits = new Dictionary<string, int>();
        int largestBatch = 0;
        bool sawEveryPendingReturn = true;
        for (int tick = 0; tick < 512; tick++)
        {
            var batch = schedule.Advance();
            sawEveryPendingReturn &= batch.Contains("pending-return");
            largestBatch = Math.Max(largestBatch, batch.Count);
            foreach (var token in batch)
            {
                if (token != "pending-return")
                {
                    heldVisits.TryGetValue(token, out int visitsSoFar);
                    heldVisits[token] = visitsSoFar + 1;
                }
                schedule.Schedule(token, 6, waitingForDock: token != "pending-return");
            }
        }
        check(sawEveryPendingReturn, "a transfer confirming native removal remains on the next tick");
        check(largestBatch < 64, "waiting dock retries from a large saved fleet are staggered");
        check(heldVisits.Count == 2048, "all held credits retry for a dock");
        foreach (var visitsSoFar in heldVisits.Values)
            check(visitsSoFar == 2, "each held credit retries once per 256 ticks");

        schedule.Clear();
        const int lost = 2305;
        for (int i = 0; i < lost; i++)
        {
            schedule.ScheduleRestoredLoss("lost-" + i);
            schedule.ScheduleRestoredLoss("lost-" + i);
        }
        check(schedule.RestoringCount == lost, "repeated restore registration cannot duplicate a loss");
        schedule.Schedule("arriving", 0);
        int processed = 0;
        while (schedule.RestoringCount > 0)
        {
            var first = "lost-" + processed;
            check(schedule.Restoring(first), "the provider must leave deferred losses alone");
            var due = schedule.Advance();
            check(due.Contains("arriving") && due.Count <= ReturnScanSchedule.RestoreBudget + 1,
                "live riders stay observable while a large backlog drains");
            check(!schedule.Restoring(first), "a processed loss leaves the pending index");
            foreach (var token in due)
                if (token != "arriving") check(token == "lost-" + processed++, "each missing loan is checked once in order");
            schedule.Schedule("arriving", 0);
        }
        check(processed == lost, "every restored loss was visited");
        schedule.ScheduleRestoredLoss("old-city");
        schedule.Clear();
        check(!schedule.Restoring("old-city") && schedule.RestoringCount == 0, "reload clears stale losses");
        // Reuse creates a distinct lease ID. It must enter the next pass even if
        // the old idle token is still queued, including after a saved-city load.
        schedule.Schedule("new-renter", 0);
        check(schedule.Advance().Contains("new-renter"), "reuse is immediately observed");
        schedule.Clear();
        schedule.Schedule("restored", 0);
        var restored = schedule.Advance();
        check(restored.Count == 1 && restored[0] == "restored", "loading drops every old token");
    }
}
