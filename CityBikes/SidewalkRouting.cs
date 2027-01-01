using System;
using Game.Common;
using Game.Prefabs;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;

namespace Bikeshareprototype;

// The parking edge is a native BicycleParking edge in both directions. Use
// the pathfinder's vehicle exclusion mask to distinguish a non-rental request
// without changing any actual vehicle, path weight, road type or destination.
internal static class SidewalkRouting
{
    internal const CarTypes PrivateBicycle = (CarTypes)0x8000;
}

public partial class BikeshareProbeSystem
{
    private bool _hasSidewalkDocks;
    private bool _dockMaskAvailable;
    internal bool CanRouteDockReturns => _hasSidewalkDocks && _dockMaskAvailable &&
        !_rackQueueFailure && RentalQueues != null && RentalWriters != null;

    private void EnableSidewalkRouting(Entity lane)
    {
        if (!_hasSidewalkDocks)
        {
            _hasSidewalkDocks = true;
            _dockMaskAvailable = DockMaskAvailable();
            if (!CanRouteDockReturns)
                Mod.Log.Warn("Sidewalk parking filter unavailable. Keeping pickup-only docks.");
        }
        // The first projection can precede service discovery. Refresh it once
        // after the bicycle request filter is active, including after a load.
        if (CanRouteDockReturns && _garageDiscovered.Add(lane) && !EntityManager.HasComponent<PathfindUpdated>(lane))
            EntityManager.AddComponent<PathfindUpdated>(lane);
    }

    private bool DockMaskAvailable()
    {
        foreach (CarTypes type in Enum.GetValues(typeof(CarTypes)))
            if ((type & SidewalkRouting.PrivateBicycle) != 0) return false;
        using var query = EntityManager.CreateEntityQuery(new EntityQueryDesc {
            All = new[] { ComponentType.ReadOnly<CarLaneData>() },
            Options = EntityQueryOptions.IncludePrefab | EntityQueryOptions.IncludeDisabledEntities
        });
        using var lanes = query.ToComponentDataArray<CarLaneData>(Allocator.Temp);
        foreach (var lane in lanes)
            if ((lane.m_RestrictedCarTypes & SidewalkRouting.PrivateBicycle) != 0) return false;
        return true;
    }
}
