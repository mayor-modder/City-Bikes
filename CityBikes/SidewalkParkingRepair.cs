using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Vehicles;
using Unity.Entities;

namespace Bikeshareprototype;

// A demolished or damaged public rack triggers a second, independent search
// that ignores pathfinding. Keep dedicated docks out of this fallback only.
// The native repair code always accepts an already assigned lane for slot
// correction, even when it skips that lane for new arrivals.
public sealed partial class ReserveDockParkingSystem : GameSystemBase
{
    private readonly List<Entity> _reserved = new();

    protected override void OnCreate()
    {
        base.OnCreate();
        RequireForUpdate(GetEntityQuery(new EntityQueryDesc {
            All = new[] { ComponentType.ReadOnly<Updated>() },
            Any = new[] { ComponentType.ReadOnly<FixParkingLocation>(), ComponentType.ReadOnly<ParkingLane>() },
            None = new[] { ComponentType.ReadOnly<Game.Tools.Temp>() }
        }, new EntityQueryDesc {
            All = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<ParkingLane>() },
            None = new[] { ComponentType.ReadOnly<Game.Tools.Temp>() }
        }));
    }

    protected override void OnUpdate()
    {
        var service = World.GetExistingSystemManaged<BikeshareProbeSystem>();
        if (service != null) service.ReserveForParkingRepair(_reserved);
    }

    internal void Restore()
    {
        foreach (var lane in _reserved)
        {
            if (!EntityManager.HasComponent<ParkingLane>(lane)) continue;
            var parking = EntityManager.GetComponentData<ParkingLane>(lane);
            parking.m_Flags &= ~ParkingLaneFlags.ParkingDisabled;
            EntityManager.SetComponentData(lane, parking);
        }
        _reserved.Clear();
    }
}

public sealed partial class RestoreDockParkingSystem : GameSystemBase
{
    protected override void OnUpdate() => World.GetExistingSystemManaged<ReserveDockParkingSystem>()?.Restore();
}

public partial class BikeshareProbeSystem
{
    internal void ReserveForParkingRepair(List<Entity> reserved)
    {
        if (!_hasSidewalkDocks) return;
        foreach (var station in _stations.Values)
        {
            if (station.Sidewalk == null || station.Pickups.Count != 1) continue;
            var lane = station.Pickups[0].Lane;
            if (!IsDedicatedDock(lane)) continue;
            var parking = EntityManager.GetComponentData<ParkingLane>(lane);
            if ((parking.m_Flags & ParkingLaneFlags.ParkingDisabled) != 0) continue;
            reserved.Add(lane);
            parking.m_Flags |= ParkingLaneFlags.ParkingDisabled;
            EntityManager.SetComponentData(lane, parking);
        }
    }
}
