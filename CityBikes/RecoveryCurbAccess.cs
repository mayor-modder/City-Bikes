using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    // This exception belongs only to a stranded van manifest. An ordinary
    // bicycle, custodian or foreign marker cannot authorize a curb pickup.
    internal bool IsStrandedVanCargo(Entity marker, float3 position)
    {
        foreach (var tour in _tours.Values)
            if (tour.State == 3 && !tour.Heavy && tour.Recovery == marker &&
                tour.RecoveryPositionKnown && math.distancesq(position, tour.RecoveryPosition) <= 1f &&
                Cargo(tour).Count > 0) return true;
        return false;
    }
}

public partial class DistributionVanSystem
{
    // Old vehicles sometimes disappeared at the very end of a road lane or
    // on a turn. Keep their original Transform. Only the legal stop goes in
    // AccessLane. This link is rebuilt from live geometry after a reload.
    private readonly Dictionary<Entity, Entity> _cargoWitnesses = new Dictionary<Entity, Entity>();

    internal void ForgetRecoveryAccess(Entity marker)
    {
        _cargoWitnesses.Remove(marker);
        _recoveryLaneRetry.Remove(marker);
    }

    private bool LocalCargoRoad(Entity road) =>
        Live(road) && EntityManager.HasComponent<Road>(road) &&
        !EntityManager.HasComponent<Game.Tools.Temp>(road) && WalkableRoad(road);

    // Both ends of a turn must still join local streets at this exact node.
    // Never infer a crossing from distance to an unrelated road above/below.
    private Entity TurnRoad(Entity node, int ownerIndex)
    {
        foreach (var connected in EntityManager.GetBuffer<ConnectedEdge>(node, true))
        {
            var road = connected.m_Edge;
            if (road.Index != ownerIndex || !LocalCargoRoad(road)) continue;
            var edge = EntityManager.GetComponentData<Edge>(road);
            if (edge.m_Start == node || edge.m_End == node) return road;
        }
        return Entity.Null;
    }

    private bool TryCargoCurb(Entity witness, float3 original, out LoadingStop stop, out float offset)
    {
        stop = new LoadingStop { Walk = float.PositiveInfinity };
        offset = -1;
        if (!LoadingLane(witness) || !EntityManager.HasComponent<Owner>(witness) ||
            EntityManager.HasComponent<Game.Tools.Temp>(witness) || !PermitsCars(witness)) return false;
        var curve = EntityManager.GetComponentData<Curve>(witness).m_Bezier;
        MathUtils.Distance(curve, original, out var delta);
        var observed = MathUtils.Position(curve, delta);
        var gap = math.distancesq(observed, original);
        if (!RecoveryLanePolicy.CanPin(true, gap)) return false;
        offset = math.sqrt(gap);
        var owner = EntityManager.GetComponentData<Owner>(witness).m_Owner;
        if (!Live(owner) || EntityManager.HasComponent<Game.Tools.Temp>(owner)) return false;
        if (LocalCargoRoad(owner))
        {
            ConsiderCurbLoadingRoad(owner, observed, offset, ref stop);
        }
        else
        {
            if (!EntityManager.HasComponent<Node>(owner) || !EntityManager.HasBuffer<ConnectedEdge>(owner) ||
                !EntityManager.HasComponent<Lane>(witness)) return false;
            var lane = EntityManager.GetComponentData<Lane>(witness);
            var start = TurnRoad(owner, lane.m_StartNode.GetOwnerIndex());
            var end = TurnRoad(owner, lane.m_EndNode.GetOwnerIndex());
            if (start == Entity.Null || end == Entity.Null) return false;
            ConsiderCurbLoadingRoad(start, curve.a, offset + MathUtils.Length(curve, new Bounds1(0, delta)), ref stop);
            ConsiderCurbLoadingRoad(end, curve.d, offset + MathUtils.Length(curve, new Bounds1(delta, 1)), ref stop);
        }
        return stop.Lane != Entity.Null && RecoveryLanePolicy.CanWalk(gap, stop.Walk, stop.Position.y - original.y);
    }

    // Re-evaluate the original lane, both road connections, the legal curb
    // and the full walk again when the path lands and when cargo is claimed.
    internal bool CargoAccessProof(Entity marker, bool heavy, out float walk, out float offset, out Entity witness)
    {
        walk = offset = -1;
        witness = Entity.Null;
        if (!Live(marker) || !EntityManager.HasComponent<CityBikesRecoveryPoint>(marker) ||
            !EntityManager.HasComponent<Transform>(marker) || !EntityManager.HasComponent<AccessLane>(marker)) return false;
        var access = EntityManager.GetComponentData<AccessLane>(marker);
        if (!LoadingGeometry(access.m_Lane, access.m_CurvePos, out var pinned, heavy)) return false;
        var original = EntityManager.GetComponentData<Transform>(marker).m_Position;
        if (RecoveryLanePolicy.CanPin(true, math.distancesq(pinned, original)))
        {
            walk = 0;
            offset = math.distance(pinned, original);
            witness = access.m_Lane;
            return true;
        }
        if (heavy || !_cargoWitnesses.TryGetValue(marker, out witness) ||
            !TryCargoCurb(witness, original, out var stop, out offset) || stop.Lane != access.m_Lane ||
            math.distancesq(stop.Position, pinned) > .01f) return false;
        walk = stop.Walk;
        return true;
    }
}
