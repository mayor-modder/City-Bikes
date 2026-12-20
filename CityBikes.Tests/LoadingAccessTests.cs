using System;
using System.Linq;
using System.Collections.Generic;
using Bikeshareprototype;
internal static class LoadingAccessTests
{
    internal static void Run(Action<bool,string> check)
    {
        // Simulate a save and reload partway through an old city cleanup.
        const int count = 250001;
        var candidates = Enumerable.Range(1,count).ToArray();
        var live = new HashSet<int>(candidates);
        var claimed = new HashSet<int> { 5, 55000 };
        var sweep = new StopMarkerSweep<int>();
        uint frame = 1;
        sweep.Start(frame, candidates);
        int maxWork = 0;
        bool once = true;
        bool restarted = false;
        while (sweep.Remaining > 0)
        {
            var batch = sweep.Take(frame);
            maxWork = Math.Max(maxWork, batch.Count);
            foreach (int marker in batch)
                if (StopMarkerPolicy.Disposable(claimed.Contains(marker), (StopMarkerKind)(1 << (marker % 4)), true, true, true, 4))
                    once &= live.Remove(marker);
            if (!restarted && sweep.Remaining < count - 10000)
            {
                claimed.Add(count);
                sweep.Reset();
                check(sweep.Due(frame), "a reload uses the surviving entities in the new city");
                sweep.Start(frame, live.Reverse().ToArray());
                restarted = true;
            }
            frame += 4;
        }
        check(restarted && once && live.SetEquals(claimed) && maxWork == StopMarkerPolicy.BatchSize,
            "a bounded migration survives reordered handles, in-flight claims and a save halfway through");
        check(!sweep.Due(frame) && sweep.Due(frame + StopMarkerPolicy.AuditInterval), "normal use only triggers occasional audits");
        claimed.Remove(5);
        sweep.Start(frame + StopMarkerPolicy.AuditInterval, live.ToArray());
        foreach (int marker in sweep.Take(frame + StopMarkerPolicy.AuditInterval))
            if (!claimed.Contains(marker)) live.Remove(marker);
        check(live.SetEquals(claimed), "later audits catch a released helper without touching live claims");
        sweep.Reset();
        sweep.Start(1, Array.Empty<int>());
        check(!sweep.Due(2) && sweep.Remaining == 0, "a clean city avoids repeating the query every tick");
        check(RecoveryLanePolicy.CanWalk(9f,32f,3f) && RecoveryLanePolicy.CanWalk(0,4,-3f),
            "a legal stop beside the same observed lane can serve a short handoff");
        check(!RecoveryLanePolicy.CanWalk(9.01f,15,0) && !RecoveryLanePolicy.CanWalk(1,32.1f,0) &&
            !RecoveryLanePolicy.CanWalk(1,12,-3.1f) && !RecoveryLanePolicy.CanWalk(4,1,0) &&
            !RecoveryLanePolicy.CanWalk(float.NaN,1,0) && !RecoveryLanePolicy.CanWalk(0,float.PositiveInfinity,0) &&
            !RecoveryLanePolicy.CanWalk(1,10,float.NaN),
            "a handoff cannot stretch the original lane proof, cross levels or bypass the carry limit");
        check(RecoveryLanePolicy.CanPin(true,0),"Exact observed roadside cargo position can bind its lane");
        check(RecoveryLanePolicy.CanPin(true,9),"Lane within 3m observation tolerance can be pinned");
        check(!RecoveryLanePolicy.CanPin(true,9.01f),"Cargo must not move to a more distant road");
        check(!RecoveryLanePolicy.CanPin(true,32.1f*32.1f),"Historical source endpoint32m away is not cargo access");
        check(!RecoveryLanePolicy.CanPin(false,0),"Highway/restricted or unknown lane is not cargo access");
        check(!RecoveryLanePolicy.CanPin(true,float.NaN)&&!RecoveryLanePolicy.CanPin(true,float.PositiveInfinity)&&!RecoveryLanePolicy.CanPin(true,-1),"Unknown or invalid recovery geometry is rejected");
        check(!DistributionPolicy.ValidLoadingAccess(false,false,12),"Nearby but disconnected stacked road is not loading access");
        check(!DistributionPolicy.ValidLoadingAccess(true,true,12),"A highway cannot be used as a loading point");
        check(DistributionPolicy.ValidLoadingAccess(false,true,200),"Connected local access at walking limit is allowed");
        check(!DistributionPolicy.ValidLoadingAccess(false,true,200.1f),"Long pedestrian detour is rejected");
        check(!DistributionPolicy.ValidLoadingAccess(false,true,float.NaN),"Unknown walk geometry fails closed");
        check(!DistributionPolicy.ValidLoadingAccess(false,true,float.PositiveInfinity),"Infinite walking geometry fails closed");
        check(!DistributionPolicy.ValidLoadingAccess(false,true,-1),"Negative walk length fails closed");
        check(DistributionPolicy.VehicleTitle(false)=="City Bikes Distribution Van","Van uses approved name without cargo suffix");
        check(DistributionPolicy.VehicleTitle(true)=="City Bikes Distribution Truck","Truck uses approved name without cargo suffix");
    }
}
