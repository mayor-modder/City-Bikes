using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Serialization.Entities;
using Game.Common;
using Game.Pathfind;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;
using Transform=Game.Objects.Transform;
namespace Bikeshareprototype;
public struct CityBikesRouteEstimate : IComponentData,ISerializable
{
    public int Marker;
    public void Serialize<TWriter>(TWriter w) where TWriter:IWriter=>w.Write(Marker);
    public void Deserialize<TReader>(TReader r) where TReader:IReader=>r.Read(out Marker);
}
// Unlike temporary path estimates, a tour area survives pickup deletion and saves.
public struct CityBikesCollectionArea : IComponentData,ISerializable
{
    public int Marker;
    public void Serialize<TWriter>(TWriter w) where TWriter:IWriter=>w.Write(Marker);
    public void Deserialize<TReader>(TReader r) where TReader:IReader=>r.Read(out Marker);
}
public partial class DistributionVanSystem
{
    private sealed class RoadEstimate
    {
        public Entity Request, Origin, Destination;
        public uint Frame, LastPolled;
        public float Distance=float.NaN;
    }
    // The spatial key groups nearby pickups; the canonical rack anchor identifies
    // the geometry used for a particular estimate.
    private readonly Dictionary<(bool Heavy, string From, string To, CollectionAnchor? FromRack, CollectionAnchor? ToRack), RoadEstimate> _roadEstimates = new();
    private readonly Dictionary<string,CollectionAnchor> _collectionAnchors=new Dictionary<string,CollectionAnchor>();
    private readonly Dictionary<Entity,(float3 Position,CollectionAnchor Anchor)> _bikeAnchors=new Dictionary<Entity,(float3,CollectionAnchor)>();
    private uint _costFrame;
    private int _costRequests;
    private readonly HashSet<CollectionAnchor> _pendingAnchors = new HashSet<CollectionAnchor>();
    internal int CollectionCostRequests {get;private set;}
    internal int CollectionCostCacheCount=>_roadEstimates.Count;
    internal int CollectionCostPending=>_roadEstimates.Values.Count(c=>float.IsNaN(c.Distance));
    private void ResetCollectionCosts()
    {
        _roadEstimates.Clear();_collectionAnchors.Clear();_bikeAnchors.Clear();_pendingAnchors.Clear();
        _costFrame=0;_costRequests=0;CollectionCostRequests=0;
    }
    // A curbside collector has less than one planning period to leave.
    // Poll only the requested result between planning passes. This neither
    // submits new work nor resets the dispatch request budget.
    private void PollRoadEstimate(RoadEstimate entry, Entity terminal)
    {
        if (!float.IsNaN(entry.Distance) || entry.LastPolled == _simulation.frameIndex || !Live(entry.Request)) return;
        entry.LastPolled = _simulation.frameIndex;
        var state = EntityManager.GetComponentData<PathOwner>(entry.Request).m_State;
        if ((state & PathFlags.Pending) != 0) return;
        var distance = EntityManager.GetComponentData<PathInformation>(entry.Request).m_Distance;
        var path = EntityManager.GetBuffer<PathElement>(entry.Request, true);
        var reachesStop = terminal == Entity.Null || path.Length > 0 && path[path.Length - 1].m_Target == terminal;
        entry.Distance = (state & PathFlags.Updated) != 0 && (state & (PathFlags.Failed | PathFlags.Stuck)) == 0 &&
            distance >= 0 && math.isfinite(distance) && reachesStop ? distance : float.PositiveInfinity;
        Delete(entry.Request);
        entry.Request = Entity.Null;
    }

    // Historical helpers are handled by the same bounded cleanup as all other
    // stops. Only this session's native requests and their targets are live.
    internal void ProtectCostHelpers(HashSet<Entity> keep)
    {
        foreach (var entry in _roadEstimates.Values)
        {
            if (entry.Request == Entity.Null) continue;
            keep.Add(entry.Request);
            // A raw target can be a saved recovery point or a tour's area.
            keep.Add(entry.Origin);
            keep.Add(entry.Destination);
        }
        foreach (var anchor in _collectionAnchors.Values)
            if (anchor.Target != Entity.Null) keep.Add(anchor.Target);
    }

    internal void BeginCollectionPlanning(uint frame)
    {
        const uint interval = CollectionSeedSearch.DispatchIntervalFrames;
        if (_costFrame / interval == frame / interval) return;
        _costFrame=frame;_costRequests=0;
        if(_bikeAnchors.Count>4096)_bikeAnchors.Clear();
        _pendingAnchors.Clear();
        foreach(var pair in _roadEstimates.ToArray())
        {
            var entry=pair.Value;
            PollRoadEstimate(entry, pair.Key.ToRack?.RoadLane ?? Entity.Null);
            if(frame-entry.Frame>CargoDepotPolicy.RouteEstimateLifetime||float.IsNaN(entry.Distance)&&!Live(entry.Request))
            {Delete(entry.Request);_roadEstimates.Remove(pair.Key);}
            else if (entry.Request != Entity.Null)
            {
                if (pair.Key.FromRack != null) _pendingAnchors.Add(pair.Key.FromRack);
                if (pair.Key.ToRack != null) _pendingAnchors.Add(pair.Key.ToRack);
            }
        }
        // Results use lane geometry and distance after the native request has
        // finished. Shared endpoints stay live until the last request finishes.
        foreach (var anchor in _collectionAnchors.Values)
        {
            if (anchor.Target == Entity.Null || _pendingAnchors.Contains(anchor)) continue;
            if (Live(anchor.Target) && EntityManager.HasComponent<CityBikesRouteEstimate>(anchor.Target))
                Delete(anchor.Target);
            anchor.Target = Entity.Null;
        }
        if (_collectionAnchors.Count >= 2048 && CollectionCostPending == 0)
        {
            _collectionAnchors.Clear();
            _bikeAnchors.Clear();
        }
    }
    internal bool TryCollectionAnchor(Entity target,out CollectionAnchor anchor)
    {
        anchor=null!;
        if(!Live(target)||!EntityManager.HasComponent<Transform>(target))return false;
        var position=EntityManager.GetComponentData<Transform>(target).m_Position;
        if (EntityManager.HasComponent<CityBikesRecoveryPoint>(target))
        {
            if (!PinRecoveryLane(target)) return false;
            var access = EntityManager.GetComponentData<AccessLane>(target);
            var keyAtStop = "recovery:" + ProbeJournal.Key(target) + ":" + ProbeJournal.Key(access.m_Lane) +
                ":" + (int)math.round(access.m_CurvePos * 100000);
            anchor = new CollectionAnchor { Key = keyAtStop, Target = target, Position = position };
            return true;
        }
        if(!EntityManager.HasComponent<Game.Vehicles.ParkedCar>(target) && !EntityManager.HasComponent<Game.Buildings.Building>(target))
        {var entityKey="entity:"+ProbeJournal.Key(target);entityKey+=":"+(int)math.floor(position.x/8)+":"+(int)math.floor(position.z/8);anchor=new CollectionAnchor{Key=entityKey,Target=target,Position=position};return true;}
        var isStation = EntityManager.HasComponent<Game.Buildings.Building>(target);
        if(!isStation&&_bikeAnchors.TryGetValue(target,out var cached)&&math.distancesq(position,cached.Position)<0.01f&&ValidCollectionAnchor(cached.Anchor))
        {anchor=cached.Anchor;return true;}
        LoadingStop stop;
        if (isStation ? !PlannedStationStop(target, out stop) : !TryLoadingStop(target, out stop)) return false;
        // Same legal lane and an 8m spatial cell ensures one stop is within the
        // existing 15m loading tolerance of every bike grouped here.
        var key=(EntityManager.HasComponent<Game.Buildings.Building>(target)?"station:"+ProbeJournal.Key(target)+":":"")+ProbeJournal.Key(stop.Lane)+":"+(int)math.floor(stop.Position.x/8)+":"+(int)math.floor(stop.Position.z/8);
        if(!_collectionAnchors.TryGetValue(key,out anchor!)||!ValidCollectionAnchor(anchor))
        {
            if(anchor!=null)InvalidateCollectionAnchor(anchor);
            if(_collectionAnchors.Count>=2048)return false;
            anchor = new CollectionAnchor
            {
                Key = key, Position = stop.Position, RoadLane = stop.Lane, CurvePosition = stop.Delta
            };
            _collectionAnchors[key] = anchor;
        }
        if (!isStation) _bikeAnchors[target]=(position,anchor);
        return true;
    }
    // Route planning already priced departures from this stop. Retain that
    // anchor through native bike removal and reuse it only at verified arrival.
    internal bool TryCollectionOrigin(DistributionTrip trip, out CollectionAnchor origin)
    {
        if (trip.LoadingAnchor is { } loading && AtRecordedLoadingPoint(trip) && ValidCollectionAnchor(loading))
        {
            origin = loading;
            return true;
        }
        // The replacement's onward trip was priced from the cargo marker.
        // Reuse that route only while the van is at that exact live rendezvous.
        if (Live(trip.Target) && EntityManager.HasComponent<CityBikesRecoveryPoint>(trip.Target) &&
            AtPickup(trip, trip.Target) && TryCollectionAnchor(trip.Target, out origin)) return true;
        return TryCollectionAnchor(trip.Van, out origin);
    }

    internal Entity RetainCollectionArea(CollectionAnchor anchor)
    {
        if(!ValidCollectionAnchor(anchor))return Entity.Null;
        var access = new AccessLane(anchor.RoadLane, anchor.CurvePosition);
        if (anchor.RoadLane == Entity.Null)
        {
            if (!EntityManager.HasComponent<AccessLane>(anchor.Target)) return anchor.Target;
            access = EntityManager.GetComponentData<AccessLane>(anchor.Target);
        }
        var marker=EntityManager.CreateEntity(typeof(Transform),typeof(AccessLane),typeof(CityBikesCollectionArea));
        EntityManager.SetComponentData(marker,new Transform(anchor.Position,quaternion.identity));
        EntityManager.SetComponentData(marker,access);
        return marker;
    }
    internal bool TryCollectionArea(DistributionTour tour, out CollectionAnchor anchor)
    {
        // The durable marker identifies the area after a reload. While the
        // original lane point is still valid, use its already priced road legs.
        var target = tour.CollectionArea;
        if (!TryCollectionAnchor(target, out anchor) ||
            !(math.distancesq(anchor.Position, tour.AreaPosition) < 1) || !ValidCollectionAnchor(anchor)) return false;
        if (tour.PlannedArea is { } planned && EntityManager.HasComponent<CityBikesCollectionArea>(target))
        {
            var access = EntityManager.GetComponentData<AccessLane>(target);
            if (planned.MatchesArea(access.m_Lane, access.m_CurvePos, anchor.Position) && ValidCollectionAnchor(planned))
                anchor = planned;
            else tour.PlannedArea = null;
        }
        return true;
    }
    internal void ReleaseCollectionArea(Entity target)
    {
        if (Live(target) && EntityManager.HasComponent<CityBikesCollectionArea>(target))
            World.GetExistingSystemManaged<BikeshareProbeSystem>()?.RecheckReleasedStop(target);
    }
    private bool ValidCollectionAnchor(CollectionAnchor anchor)
    {
        if (anchor.RoadLane != Entity.Null)
            return _collectionAnchors.TryGetValue(anchor.Key, out var current) && ReferenceEquals(current, anchor) &&
                RoadAnchorStillValid(anchor, anchor.RoadLane, anchor.CurvePosition);
        if(!Live(anchor.Target))return false;
        if(EntityManager.HasComponent<CityBikesRecoveryPoint>(anchor.Target))return PinRecoveryLane(anchor.Target);
        if(!EntityManager.HasComponent<CityBikesRouteEstimate>(anchor.Target)&&!EntityManager.HasComponent<CityBikesCollectionArea>(anchor.Target))return true;
        if(!EntityManager.HasComponent<AccessLane>(anchor.Target))return false;
        var access=EntityManager.GetComponentData<AccessLane>(anchor.Target);
        return RoadAnchorStillValid(anchor, access.m_Lane, access.m_CurvePos);
    }
    private bool RoadAnchorStillValid(CollectionAnchor anchor, Entity lane, float curvePosition)
    {
        return LoadingGeometry(lane, curvePosition, out var expected, heavy: false) &&
            math.distancesq(expected, anchor.Position) < 1;
    }
    private Entity CollectionRouteTarget(CollectionAnchor anchor)
    {
        if (anchor.RoadLane == Entity.Null) return anchor.Target;
        if (Live(anchor.Target)) return anchor.Target;
        var marker = EntityManager.CreateEntity(typeof(Transform), typeof(AccessLane), typeof(CityBikesRouteEstimate));
        EntityManager.SetComponentData(marker, new Transform(anchor.Position, quaternion.identity));
        EntityManager.SetComponentData(marker, new AccessLane(anchor.RoadLane, anchor.CurvePosition));
        anchor.Target = marker;
        return marker;
    }
    private void InvalidateCollectionAnchor(CollectionAnchor anchor)
    {
        var rack = anchor.RoadLane == Entity.Null ? null : anchor;
        foreach (var pair in _roadEstimates.Where(p =>
            (p.Key.From == anchor.Key && ReferenceEquals(p.Key.FromRack, rack)) ||
            (p.Key.To == anchor.Key && ReferenceEquals(p.Key.ToRack, rack))).ToArray())
        {Delete(pair.Value.Request);_roadEstimates.Remove(pair.Key);}
        if(_collectionAnchors.TryGetValue(anchor.Key,out var current)&&ReferenceEquals(current, anchor))_collectionAnchors.Remove(anchor.Key);
        if(Live(anchor.Target)&&EntityManager.HasComponent<CityBikesRouteEstimate>(anchor.Target))Delete(anchor.Target);
    }
    internal bool CanAnchorTruck(CollectionAnchor anchor)
    {
        if (anchor.RoadLane != Entity.Null)
            return LoadingGeometry(anchor.RoadLane, anchor.CurvePosition, out _, heavy: true);
        if (!Live(anchor.Target) || !EntityManager.HasComponent<CityBikesRecoveryPoint>(anchor.Target)) return true;
        if (!EntityManager.HasComponent<AccessLane>(anchor.Target)) return false;
        var access = EntityManager.GetComponentData<AccessLane>(anchor.Target);
        return LoadingGeometry(access.m_Lane, access.m_CurvePos, out _, heavy: true);
    }

    internal float CollectionRoadDistance(CollectionAnchor from,CollectionAnchor to,bool heavy)
    {
        if(!ValidCollectionAnchor(from)){InvalidateCollectionAnchor(from);return float.PositiveInfinity;}
        if(!ValidCollectionAnchor(to)){InvalidateCollectionAnchor(to);return float.PositiveInfinity;}
        if (heavy && (!CanAnchorTruck(from) || !CanAnchorTruck(to))) return float.PositiveInfinity;
        if (from.Key == to.Key || from.RoadLane != Entity.Null && from.RoadLane == to.RoadLane &&
            from.CurvePosition == to.CurvePosition) return 0;
        var key=(heavy, from.Key, to.Key, from.RoadLane == Entity.Null ? null : from, to.RoadLane == Entity.Null ? null : to);
        if (_roadEstimates.TryGetValue(key, out var known))
        {
            PollRoadEstimate(known, to.RoadLane);
            return known.Distance;
        }
        if(_costRequests>=32||CollectionCostPending>=64)return float.NaN;
        if(!ReadyVehicle(heavy,out var prefab))return float.PositiveInfinity;
        if(_roadEstimates.Count>=2048)
        {
            var oldest=_roadEstimates.Where(p=>!float.IsNaN(p.Value.Distance)).OrderBy(p=>p.Value.Frame).FirstOrDefault();
            if(oldest.Value==null)return float.NaN;
            _roadEstimates.Remove(oldest.Key);
        }
        var fromTarget = CollectionRouteTarget(from);
        var toTarget = CollectionRouteTarget(to);
        if (fromTarget == Entity.Null || toTarget == Entity.Null) return float.NaN;
        var request=EntityManager.CreateEntity(typeof(PathOwner),typeof(PathInformation),typeof(CityBikesRouteEstimate));
        EntityManager.AddBuffer<PathElement>(request);EntityManager.SetComponentData(request,new PathOwner(PathFlags.Pending));
        var origin=new SetupQueueTarget{m_Type=SetupTargetType.CurrentLocation,m_Methods=PathMethod.Road,m_RoadTypes=Game.Net.RoadTypes.Car,m_Entity=fromTarget,m_Value2=0};
        var target=new SetupQueueTarget{m_Type=SetupTargetType.CurrentLocation,m_Methods=PathMethod.Road,m_RoadTypes=Game.Net.RoadTypes.Car,m_Entity=toTarget,m_Value2=0};
        _paths.GetQueue(this,64).AsParallelWriter().Enqueue(new SetupQueueItem(request,Parameters(prefab),origin,target));_paths.AddQueueWriter(default);
        _roadEstimates[key]=new RoadEstimate{Request=request,Origin=fromTarget,Destination=toTarget,Frame=_costFrame,LastPolled=_simulation.frameIndex};_costRequests++;CollectionCostRequests++;
        return float.NaN;
    }
}
