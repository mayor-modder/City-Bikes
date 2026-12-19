using System;

namespace Bikeshareprototype;

// Simulation frames only. Saved counters start on observed failures, never
// from the historical Retries field (which also counts unrelated reroutes).
[Serializable]
internal sealed class RecoveryProgress
{
    internal const int FailureLimit = 6;
    public bool blocked;
    public uint since;
    public int failures;
    internal bool Suspended => failures >= FailureLimit;
    internal uint Age(uint frame) => blocked ? unchecked(frame - since) : 0;

    // Only called for detached cargo with an identified, unchanged pickup.
    internal bool ObserveAccess(bool usable, uint frame, uint day)
    {
        if (usable)
        {
            if (blocked) Resume();
            ClearAccessClock();
            return false;
        }
        // A small unsigned delta across the frame counter wrap is valid.
        if (!blocked || Age(frame) > int.MaxValue)
        {
            blocked = true;
            since = frame;
        }
        return day != 0 && Age(frame) >= day;
    }

    internal void ClearAccessClock()
    {
        blocked = false;
        since = 0;
    }

    internal uint RecordFailure()
    {
        failures = Math.Min(FailureLimit, failures + 1);
        return 4096u << (failures - 1);
    }

    internal void Resume() => failures = 0;
}
