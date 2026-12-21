using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game.Common;
using Game.Net;
using Game.Routes;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform=Game.Objects.Transform;
using NetCarLane=Game.Net.CarLane;
using NetCarFlags=Game.Net.CarLaneFlags;
namespace Bikeshareprototype;

public struct CityBikesLoadingPoint : IComponentData,ISerializable
{
    public int Token;
    public void Serialize<TWriter>(TWriter w) where TWriter:IWriter=>w.Write(Token);
    public void Deserialize<TReader>(TReader r) where TReader:IReader=>r.Read(out Token);
}
public partial class DistributionVanSystem
{
    private struct LoadingStop {public Entity Road,Lane;public float Delta,Walk;public float3 Position;public bool FitsTruck,OnFoot;}
    private Entity AccessRoad(Entity entity)
    {
        var seen=new HashSet<Entity>();
        for(var n=0;n<16&&Live(entity)&&seen.Add(entity);n++)
        {
            if(EntityManager.HasComponent<Game.Net.Edge>(entity)&&EntityManager.HasComponent<Curve>(entity))return entity;
            if(EntityManager.HasComponent<Game.Buildings.Building>(entity))return EntityManager.GetComponentData<Game.Buildings.Building>(entity).m_RoadEdge;
            if(!EntityManager.HasComponent<Owner>(entity))break;
            entity=EntityManager.GetComponentData<Owner>(entity).m_Owner;
        }
        return Entity.Null;
    }
    private bool LoadingLane(Entity lane)
    {
        if(!Live(lane)||!EntityManager.HasComponent<NetCarLane>(lane)||!EntityManager.HasComponent<Curve>(lane))return false;
        var car=EntityManager.GetComponentData<NetCarLane>(lane);
        return car.m_AccessRestriction==Entity.Null&&(car.m_Flags&(NetCarFlags.Highway|NetCarFlags.Forbidden|NetCarFlags.PublicOnly|NetCarFlags.Runway))==0;
    }
    private bool WalkableRoad(Entity road)
    {
        if(!Live(road)||!EntityManager.HasComponent<Game.Net.Edge>(road)||!EntityManager.HasComponent<Curve>(road)||!EntityManager.HasBuffer<SubLane>(road))return false;
        var pedestrian=false;
        foreach(var entry in EntityManager.GetBuffer<SubLane>(road,true))
        {
            var lane=entry.m_SubLane;
            if(!Live(lane))continue;
            if(EntityManager.HasComponent<NetCarLane>(lane)&&(EntityManager.GetComponentData<NetCarLane>(lane).m_Flags&NetCarFlags.Highway)!=0)return false;
            if(EntityManager.HasComponent<PedestrianLane>(lane))pedestrian=true;
        }
        return pedestrian;
    }
    private void ConsiderLoadingRoad(Entity road,float3 entry,float walked,bool verifyRoadAccess,ref LoadingStop best)
    {
        // Only path-only return classification needs to know whether a public road exists.
        if (!verifyRoadAccess)
        {
            ConsiderLinkedCarParks(road, entry, walked, ref best);
            return;
        }
        ConsiderCurbLoadingRoad(road, entry, walked, ref best);
    }

    private void ConsiderCurbLoadingRoad(Entity road, float3 entry, float walked, ref LoadingStop best)
    {
        if (!WalkableRoad(road)) return;
        foreach(var sub in EntityManager.GetBuffer<SubLane>(road,true))
        {
            var lane=sub.m_SubLane;
            if(!LoadingLane(lane)||EntityManager.HasComponent<SlaveLane>(lane))continue;
            var curve=EntityManager.GetComponentData<Curve>(lane);
            MathUtils.Distance(curve.m_Bezier,entry,out var delta);
            // Keep the stop inside the edge, rather than on the junction connector.
            var margin=math.min(0.25f,8f/math.max(1,curve.m_Length));delta=math.clamp(delta,margin,1-margin);
            if (!CurbLoadingGeometry(lane, delta, out var connected, out var point) || connected != road) continue;
            var walk=walked+math.distance(entry,point);
            if(!DistributionPolicy.ValidLoadingAccess(false,true,walk)||walk>=best.Walk)continue;
            best=new LoadingStop{Road=road,Lane=lane,Delta=delta,Position=point,Walk=walk,FitsTruck=true};
        }
    }
    internal bool CanCollectFrom(Entity bike)=>TryLoadingStop(bike,out _);
    internal LoadingAccess CheckLoadingAccess(Entity bike) => FindLoadingStop(bike, out _, verifyFailure: true);
    private bool TryLoadingStop(Entity target, out LoadingStop best)
    {
        if (EntityManager.HasComponent<Game.Buildings.Building>(target)) return TryStationLoadingStop(target, out best);
        var hasBay = FindLoadingStop(target, out best, verifyFailure: false) == LoadingAccess.Reachable;
        if (hasBay && best.FitsTruck) return true;
        if (FindLoadingStop(target, out var curb, verifyFailure: true) != LoadingAccess.Reachable) return hasBay;
        best = curb;
        return true;
    }

    private LoadingAccess FindLoadingStop(Entity bike, out LoadingStop best, bool verifyFailure)
    {
        best=new LoadingStop{Walk=float.PositiveInfinity};
        if(!Live(bike)||!EntityManager.HasComponent<ParkedCar>(bike)||!EntityManager.HasComponent<Transform>(bike))return LoadingAccess.Unknown;
        var road=AccessRoad(EntityManager.GetComponentData<ParkedCar>(bike).m_Lane);
        if(!Live(road)||!EntityManager.HasComponent<Game.Net.Edge>(road)||!EntityManager.HasComponent<Curve>(road)||
            !EntityManager.HasBuffer<SubLane>(road))return LoadingAccess.Unknown;
        var position=EntityManager.GetComponentData<Transform>(bike).m_Position;
        if (!math.all(math.isfinite(position))) return LoadingAccess.Unknown;
        ConsiderLoadingRoad(road,position,0,verifyFailure,ref best);
        if (verifyFailure && best.Lane != Entity.Null) return LoadingAccess.Reachable;
        return FindLinkedLoadingStop(road, position, ref best, verifyFailure);
    }

    private LoadingAccess FindLinkedLoadingStop(Entity road, float3 position, ref LoadingStop best,
        bool verifyFailure, float approach = 0, bool station = false)
    {
        var endpoints = EntityManager.GetComponentData<Game.Net.Edge>(road);
        bool complete = verifyFailure && !station && LoadingGeometryKnown(road) && Live(endpoints.m_Start) && Live(endpoints.m_End);
        if(!WalkableRoad(road))return PathOnlyReturnPolicy.Classify(best.Lane!=Entity.Null, complete);
        var edge=EntityManager.GetComponentData<Game.Net.Edge>(road);var curve=EntityManager.GetComponentData<Curve>(road);
        var offset=MathUtils.Distance(curve.m_Bezier,position,out var delta);
        if (!math.isfinite(offset) || !math.isfinite(delta)) return PathOnlyReturnPolicy.Classify(best.Lane!=Entity.Null, false);
        var toStart=MathUtils.Length(curve.m_Bezier,new Bounds1(0,delta));
        var toEnd=MathUtils.Length(curve.m_Bezier,new Bounds1(delta,1));
        if(!math.isfinite(toStart)||!math.isfinite(toEnd))return PathOnlyReturnPolicy.Classify(best.Lane!=Entity.Null,false);
        var pending=new List<(Entity Node,float Cost)> { (edge.m_Start,approach+offset+toStart),(edge.m_End,approach+offset+toEnd) };
        var distances=new Dictionary<Entity,float>();var examined=0;
        while(pending.Count>0&&examined++<128)
        {
            var next=0;for(var n=1;n<pending.Count;n++)if(pending[n].Cost<pending[next].Cost)next=n;
            var item=pending[next];pending.RemoveAt(next);
            if (item.Cost > 200 || (verifyFailure || best.FitsTruck) && item.Cost >= best.Walk) continue;
            if(!Live(item.Node)||!EntityManager.HasComponent<Game.Net.Node>(item.Node)) { complete=false; continue; }
            if(distances.TryGetValue(item.Node,out var known)&&known<=item.Cost)continue;distances[item.Node]=item.Cost;
            if(!EntityManager.HasBuffer<ConnectedEdge>(item.Node)) { complete=false; continue; }
            var entry=EntityManager.GetComponentData<Game.Net.Node>(item.Node).m_Position;
            foreach(var connected in EntityManager.GetBuffer<ConnectedEdge>(item.Node,true))
            {
                var candidate=connected.m_Edge;
                if (complete && !LoadingGeometryKnown(candidate)) complete=false;
                if(!WalkableRoad(candidate))continue;
                var e=EntityManager.GetComponentData<Game.Net.Edge>(candidate);
                if (e.m_Start != item.Node && e.m_End != item.Node) continue;
                if (station && (EntityManager.HasComponent<Game.Tools.Temp>(candidate) || candidate == road)) continue;
                ConsiderLoadingRoad(candidate,entry,item.Cost,verifyFailure,ref best);
                if (!station && verifyFailure && best.Lane != Entity.Null) return LoadingAccess.Reachable;
                var other=e.m_Start==item.Node?e.m_End:e.m_Start;
                var cost=item.Cost+EntityManager.GetComponentData<Curve>(candidate).m_Length;
                if (cost <= 200 && (!verifyFailure && !best.FitsTruck || cost < best.Walk)) pending.Add((other, cost));
            }
        }
        return PathOnlyReturnPolicy.Classify(best.Lane!=Entity.Null, complete && pending.Count==0);
    }

    private bool LoadingGeometryKnown(Entity road)
    {
        if (!Live(road) || !EntityManager.HasComponent<Game.Net.Edge>(road) ||
            !EntityManager.HasComponent<Curve>(road) || !EntityManager.HasBuffer<SubLane>(road)) return false;
        if (EntityManager.HasComponent<Game.Tools.Temp>(road) || EntityManager.HasComponent<Updated>(road)) return false;
        var lanes = EntityManager.GetBuffer<SubLane>(road, true);
        if (lanes.Length == 0) return false;
        var curve = EntityManager.GetComponentData<Curve>(road);
        if (!math.isfinite(curve.m_Length) || curve.m_Length <= 0) return false;
        foreach (var sub in lanes)
        {
            if (!Live(sub.m_SubLane)) return false;
            if (EntityManager.HasComponent<NetCarLane>(sub.m_SubLane) && !EntityManager.HasComponent<Curve>(sub.m_SubLane)) return false;
        }
        return true;
    }
    private void DeleteLoadingPoint(DistributionTrip trip)
    {
        if(Live(trip.LoadingPoint)&&EntityManager.HasComponent<CityBikesLoadingPoint>(trip.LoadingPoint)&&EntityManager.GetComponentData<CityBikesLoadingPoint>(trip.LoadingPoint).Token==trip.Token)Delete(trip.LoadingPoint);
        trip.LoadingPoint=Entity.Null;
    }
    private bool SetupLoadingPoint(DistributionTrip trip, Entity destination, out Entity target)
    {
        target = destination;
        if (EntityManager.HasComponent<CityBikesRecoveryPoint>(destination))
        {
            if (!PinRecoveryLane(destination)) return false;
            var access = EntityManager.GetComponentData<AccessLane>(destination);
            if (!LoadingGeometry(access.m_Lane, access.m_CurvePos, out _, trip.Heavy) ||
                !LoadingLaneAvailable(trip, access.m_Lane)) return false;
            DeleteLoadingPoint(trip);
            return true;
        }
        if (!TryLoadingStop(destination, out var stop) || trip.Heavy && !stop.FitsTruck || !LoadingLaneAvailable(trip, stop.Lane)) return false;
        DeleteLoadingPoint(trip);
        target=EntityManager.CreateEntity(typeof(Transform),typeof(AccessLane),typeof(CityBikesLoadingPoint));
        EntityManager.SetComponentData(target,new Transform(stop.Position,quaternion.identity));
        EntityManager.SetComponentData(target,new AccessLane(stop.Lane,stop.Delta));
        EntityManager.SetComponentData(target,new CityBikesLoadingPoint{Token=trip.Token});trip.LoadingPoint=target;
        Mod.Log.Debug($"City Bikes loading stop: target={ProbeJournal.Key(destination)} lane={ProbeJournal.Key(stop.Lane)} walk={stop.Walk:F1}m");
        return true;
    }
    internal bool PickupLaneAvailable(CollectionAnchor anchor, string? visitingTour)
    {
        // Recovery points pin their access directly, unlike ordinary rack and station anchors.
        var lane = anchor.RoadLane;
        if (lane == Entity.Null && Live(anchor.Target) && EntityManager.HasComponent<AccessLane>(anchor.Target))
            lane = EntityManager.GetComponentData<AccessLane>(anchor.Target).m_Lane;
        if (!Live(lane)) return false;
        if (LoadingLaneAvailable(visitingTour == null ? null : Get(visitingTour), lane)) return true;
        BusyPickupChecks++;
        return false;
    }

    private bool LoadingLaneAvailable(DistributionTrip? trip, Entity lane)
    {
        foreach (var other in _trips.Values)
        {
            if (other == trip || other.State > 2) continue;
            var pin = other.LoadingPoint;
            if (pin == Entity.Null && Live(other.Target) && EntityManager.HasComponent<CityBikesRecoveryPoint>(other.Target))
                pin = other.Target;
            if (Live(pin) && EntityManager.HasComponent<AccessLane>(pin) &&
                EntityManager.GetComponentData<AccessLane>(pin).m_Lane == lane) return false;
        }
        return true;
    }

    private readonly Dictionary<Entity,uint> _recoveryLaneRetry=new Dictionary<Entity,uint>();
    private bool RecoveryAccessProof(DistributionTrip trip)
    {
        if (!Live(trip.Target) || !EntityManager.HasComponent<Transform>(trip.Target) ||
            !EntityManager.HasComponent<AccessLane>(trip.Target)) return false;
        var access = EntityManager.GetComponentData<AccessLane>(trip.Target);
        if (access.m_Lane != trip.EndpointLane ||
            !LoadingGeometry(access.m_Lane, access.m_CurvePos, out var pinned, trip.Heavy) ||
            !LoadingGeometry(trip.EndpointLane, trip.EndpointInterval.y, out var endpoint, trip.Heavy)) return false;
        return RecoveryLanePolicy.CanPin(true, math.distancesq(endpoint, pinned)) &&
            CargoAccessProof(trip.Target, trip.Heavy, out _, out _, out _);
    }
    private EntityQuery _recoveryCarLanes;

    // Most drivable sublanes do not have their own render geometry. Use
    // curve bounds, including elevation, before any per-lane ECS lookups.
    [BurstCompile]
    private struct NearbyRecoveryLanes : IJobChunk
    {
        [ReadOnly] public EntityTypeHandle Entities;
        [ReadOnly] public ComponentTypeHandle<Curve> Curves;
        public float3 Position;
        public NativeList<Entity> Candidates;

        public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
        {
            var curves = chunk.GetNativeArray(ref Curves);
            var entities = chunk.GetNativeArray(Entities);
            for (int i = 0; i < curves.Length; i++)
            {
                var curve = curves[i].m_Bezier;
                var lower = math.min(math.min(curve.a, curve.b), math.min(curve.c, curve.d));
                var upper = math.max(math.max(curve.a, curve.b), math.max(curve.c, curve.d));
                var squared = math.distancesq(Position, math.clamp(Position, lower, upper));
                if (squared <= RecoveryLanePolicy.PinDistanceSquared) Candidates.Add(entities[i]);
            }
        }
    }

    // A route failure is easier to diagnose if the first rejected stop
    // distinguishes missing geometry, a restricted lane and a local turn.
    private void ReportUnreachableCargo(Entity marker, float3 position, NativeList<Entity> lanes)
    {
        try
        {
            var detail = new List<string>();
            foreach (var lane in lanes)
            {
                var curve = EntityManager.GetComponentData<Curve>(lane);
                var offset = MathUtils.Distance(curve.m_Bezier, position, out var delta);
                if (!RecoveryLanePolicy.CanPin(true, offset * offset)) continue;
                var owner = EntityManager.GetComponentData<Owner>(lane).m_Owner;
                if (!Live(owner)) continue;
                var type = EntityManager.HasComponent<Game.Net.Node>(owner) ? "turn" :
                    EntityManager.HasComponent<Game.Net.Road>(owner) ? "road" : "other";
                var flags = EntityManager.GetComponentData<NetCarLane>(lane).m_Flags;
                detail.Add($"{type} {offset:F2}m delta={delta:F2} cars={PermitsCars(lane)} flags={flags}");
                if (detail.Count == 4) break;
            }
            Mod.Log.Info($"City Bikes no cargo stop at {ProbeJournal.Key(marker)}. Lanes within 3 m: " +
                (detail.Count == 0 ? "none" : string.Join(", ", detail)));
        }
        catch (Exception error) { Mod.Log.Warn("City Bikes cargo access diagnostics unavailable: " + error.Message); }
    }

    private bool PinRecoveryLane(Entity marker)
    {
        if(!Live(marker)||!EntityManager.HasComponent<Transform>(marker))return false;
        var position=EntityManager.GetComponentData<Transform>(marker).m_Position;
        if(!math.all(math.isfinite(position)))return false;
        if (CargoAccessProof(marker, false, out _, out _, out _)) return true;
        _cargoWitnesses.Remove(marker);
        if(_recoveryLaneRetry.TryGetValue(marker,out var retry)&&_simulation.frameIndex<retry)return false;
        // Existing saves have only a verified cargo position. Resolve exact nearby lane
        // geometry once, then retain native AccessLane on this owned marker across retries.
        var best=Entity.Null;var bestDelta=0f;var bestDistance=float.PositiveInfinity;
        using var lanes = new NativeList<Entity>(16, Allocator.TempJob);
        var nearby = new NearbyRecoveryLanes {
            Entities = GetEntityTypeHandle(), Curves = GetComponentTypeHandle<Curve>(true),
            Position = position, Candidates = lanes
        };
        nearby.Schedule(_recoveryCarLanes, Dependency).Complete();
        foreach (var lane in lanes)
        {
            var owner = EntityManager.GetComponentData<Owner>(lane).m_Owner;
            if (!Live(owner) || !EntityManager.HasComponent<Game.Buildings.Building>(owner) &&
                !EntityManager.HasComponent<Game.Net.Road>(owner)) continue;
            var curve = EntityManager.GetComponentData<Curve>(lane);
            MathUtils.Distance(curve.m_Bezier, position, out var delta);
            if (EntityManager.HasComponent<Game.Net.Road>(owner))
            {
                // A saved point just beyond the usable end of a curb may still
                // have a legal stop within the same strict 3 m tolerance.
                var margin = math.min(.25f, 8f / math.max(1, curve.m_Length));
                delta = math.clamp(delta, margin, 1f - margin);
            }
            if (!LoadingGeometry(lane, delta, out var candidate, heavy: false)) continue;
            var distance = math.distancesq(position, candidate);
            if (!RecoveryLanePolicy.CanPin(true, distance) || distance >= bestDistance) continue;
            best=lane;bestDelta=delta;bestDistance=distance;
        }
        if (best == Entity.Null && World.GetExistingSystemManaged<BikeshareProbeSystem>()?.IsStrandedCollectorCargo(marker, position) == true)
        {
            var shortest = float.PositiveInfinity;
            foreach (var witness in lanes)
            {
                if (!TryCargoCurb(witness, position, out var stop, out var offset) || stop.Walk >= shortest) continue;
                shortest = stop.Walk;
                best = stop.Lane;
                bestDelta = stop.Delta;
                bestDistance = offset * offset;
                _cargoWitnesses[marker] = witness;
            }
        }
        if(best==Entity.Null)
        {
            if (CityBikesDiagnostics.Enabled && !_recoveryLaneRetry.ContainsKey(marker))
                ReportUnreachableCargo(marker, position, lanes);
            if(_recoveryLaneRetry.Count>=256)_recoveryLaneRetry.Clear();
            _recoveryLaneRetry[marker]=_simulation.frameIndex+4096;return false;
        }
        _recoveryLaneRetry.Remove(marker);
        var pinned=new AccessLane(best,bestDelta);
        if(EntityManager.HasComponent<AccessLane>(marker))EntityManager.SetComponentData(marker,pinned);
        else EntityManager.AddComponentData(marker,pinned);
        Mod.Log.Debug($"City Bikes cargo access: marker={ProbeJournal.Key(marker)} lane={ProbeJournal.Key(best)} distance={math.sqrt(bestDistance):F2}m; original position retained");
        return true;
    }
    internal bool PickupAccessProof(DistributionTrip trip, Entity bike, out float walk, out Entity road)
    {
        walk = -1;
        road = Entity.Null;
        if (!PlannedLoadingEndpoint(trip)) return false;
        var curb = CurbLoadingGeometry(trip.EndpointLane, trip.EndpointInterval.y, out _, out _);
        LoadingStop stop;
        var found = curb ? FindLoadingStop(bike, out stop, verifyFailure: true) == LoadingAccess.Reachable :
            TryLoadingStop(bike, out stop);
        if (!found || stop.Lane != trip.EndpointLane) return false;
        road = stop.Road;
        walk = stop.Walk + math.distance(trip.Endpoint, stop.Position);
        return DistributionPolicy.ValidLoadingAccess(false, true, walk);
    }
}
