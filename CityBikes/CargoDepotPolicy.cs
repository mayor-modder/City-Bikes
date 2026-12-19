using System;
using System.Collections.Generic;
using Unity.Mathematics;
namespace Bikeshareprototype;
internal enum RecoveryDepotResult { Unavailable, Pending, SearchingReceivers, Ready }

internal static class CargoDepotPolicy
{
    internal const uint RouteEstimateLifetime = 16384;

    // Twelve planning intervals followed by four open intervals. Never hold a
    // shortage, a real reservation, or a stale estimate against a station.
    internal static bool MayUseDock(int free, int priority, int stored, int capacity, uint frame, uint plannedAt, uint firstPlan = 0) =>
        free > 0 && (free > priority || stored * 2 < capacity || frame - plannedAt >= 1024 ||
            (frame - firstPlan) % 8192 >= 6144);

    // A full station can hold a future opening only if no usable dock is
    // currently free. Among equal batches prefer the nearer handoff.
    internal static bool PreferDock(int batch, float distanceSquared, int bestBatch, float bestDistanceSquared) =>
        batch > bestBatch || batch == bestBatch && distanceSquared < bestDistanceSquared;

    internal static bool TryUseVan(DistributionTour tour, int cargo, int vanCapacity)
    {
        if (!tour.Heavy || cargo <= 0 || cargo > vanCapacity || tour.State != 3) return false;
        tour.Heavy = false;
        tour.Capacity = vanCapacity;
        tour.DeliveryReceivers.Reset();
        tour.SearchingWiderDelivery = false;
        tour.PendingDepotEpoch = "";
        return true;
    }

    internal static bool CanTryDepot(DistributionTour tour, string epoch, uint frame) =>
        epoch != tour.FailedRecoveryDepot || frame - tour.FailedRecoveryAt >= RouteEstimateLifetime;

    internal static T? FindRecoveryDepot<T>(List<T> ranked, DistributionTour tour, uint frame,
        Func<T,string> epoch, Func<T,RecoveryDepotResult> prepare) where T : class
    {
        if (tour.PendingDepotEpoch.Length != 0)
        {
            var pending = ranked.FindIndex(depot => epoch(depot) == tour.PendingDepotEpoch);
            if (pending >= 0) tour.RecoveryDepotCursor = pending;
            else tour.PendingDepotEpoch = "";
        }
        var attempts = Math.Min(3, ranked.Count);
        for (var i = 0; i < attempts; i++)
        {
            if (tour.RecoveryDepotCursor >= ranked.Count) tour.RecoveryDepotCursor = 0;
            var candidate = ranked[tour.RecoveryDepotCursor++];
            var result = prepare(candidate);
            if (result == RecoveryDepotResult.Pending || result == RecoveryDepotResult.SearchingReceivers)
            {
                // Receiver pages have their own bounded wait. Let the scan finish even in large cities.
                if (tour.PendingDepotEpoch.Length == 0 || result == RecoveryDepotResult.SearchingReceivers)
                {
                    tour.PendingDepotEpoch = epoch(candidate);
                    tour.PendingDepotSince = frame;
                }
                // Poll this depot on the next retry. A stalled estimate must eventually yield to other depots.
                if (frame - tour.PendingDepotSince < RouteEstimateLifetime) return null;
            }
            tour.PendingDepotEpoch = "";
            if (result == RecoveryDepotResult.Ready) return candidate;
        }
        return null;
    }

    internal static bool TryStage(DistributionTour tour,uint frame,int cargo,bool arrivedAtDepot,bool positionKnown,float3 position)
    {
        if(tour.State!=2||cargo<=0||!arrivedAtDepot||!positionKnown||
            !Finite(position.x)||!Finite(position.y)||!Finite(position.z))return false;
        tour.RecoveryPosition=position;tour.RecoveryPositionKnown=true;
        tour.State=3;tour.DeliveryPending=false;tour.PickupPlanning=false;tour.RetryAt=frame+4096;
        tour.Reason="Cargo parked at depot, waiting for a free dock";
        return true;
    }
    private static bool Finite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
    internal static bool CanForgetReturn(int state,int cargo) => state==2&&cargo==0;
}
