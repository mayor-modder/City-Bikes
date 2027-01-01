using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Game.Serialization;
using Game.Simulation;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Bikeshareprototype;

internal sealed class DistributionTrip
{
    public string Id = "", Error = "";
    public Entity Source, Target, Van, Trailer, Request, EndpointLane, LoadingPoint;
    public bool Heavy;
    public float3 Endpoint, TargetPosition, LastPosition;
    public float Distance;
    public uint Started, LastSample;
    public int Token;
    public bool DisplayedName;
    public int State; // 0 prepath, 1 driving, 2 arrived, 3 failed, 4 deleting
    public bool EndpointValid, Spawned, Reload;
    public bool ObsoleteRetryUsed; // Per native route leg, independent of the street and movement deadlines.
    public bool ArrivalRechecked;
    public int EndpointPathLength;
    public float2 EndpointInterval;
    public readonly VanProgressWatchdog Progress = new VanProgressWatchdog((uint)TimeSystem.kTicksPerDay);
    public readonly LoadingDwell StreetDwell = new LoadingDwell();
    public uint? PickupStarted;
    public CollectionAnchor? LoadingAnchor;
}
public struct CityBikesVan : IComponentData, ISerializable
{
    public int Token;
    public void Serialize<TWriter>(TWriter w) where TWriter : IWriter => w.Write(Token);
    public void Deserialize<TReader>(TReader r) where TReader : IReader => r.Read(out Token);
}

public struct CityBikesTrailer : IComponentData, ISerializable
{
    public int Token;
    public void Serialize<TWriter>(TWriter w) where TWriter:IWriter => w.Write(Token);
    public void Deserialize<TReader>(TReader r) where TReader:IReader => r.Read(out Token);
}

// Native car movement only. Cargo/accounting belongs to DistributionService.
public partial class DistributionVanSystem : GameSystemBase, IDefaultSerializable, ISerializable
{
    private readonly Dictionary<string, DistributionTrip> _trips = new Dictionary<string, DistributionTrip>();
    private SimulationSystem _simulation = null!;
    private PathfindSetupSystem _paths = null!;
    private VanProbePrefabSystem _prefabs = null!;
    private Entity _prefab;
    private bool _legacyCleaned;
    internal long DeferredPendingUpdates { get; private set; }
    internal long BusyPickupChecks { get; private set; }
    internal IEnumerable<DistributionTrip> Trips => _trips.Values;
    internal DistributionTrip? Get(string id) => _trips.TryGetValue(id, out var trip) ? trip : null;
    private const int UpdateInterval = 16;
    internal static readonly uint StreetStopLimit = (uint)TimeSystem.kTicksPerDay / 480;
    internal static readonly uint PickupWaitLimit = (uint)TimeSystem.kTicksPerDay / 720;
    public override int GetUpdateInterval(SystemUpdatePhase phase) => UpdateInterval;
    protected override void OnCreate()
    {
        base.OnCreate();
        _simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
        _paths = World.GetOrCreateSystemManaged<PathfindSetupSystem>();
        _recoveryCarLanes = GetEntityQuery(ComponentType.ReadOnly<Game.Net.CarLane>(),
            ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Owner>(),
            ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
        _prefabs = World.GetOrCreateSystemManaged<VanProbePrefabSystem>();
    }
    protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
    { base.OnGamePreload(purpose, mode); _trips.Clear(); _stationStops.Clear(); _recoveryLaneRetry.Clear(); _cargoWitnesses.Clear(); ResetCollectionCosts(); _prefab = Entity.Null; _legacyCleaned=false; DeferredPendingUpdates=0; BusyPickupChecks=0; }
    public void SetDefaults(Context context) => _trips.Clear();
    private bool Live(Entity e) => e != Entity.Null && EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e);
    private bool OwnVan(DistributionTrip t) => Live(t.Van) && EntityManager.HasComponent<CityBikesVan>(t.Van) &&
        EntityManager.GetComponentData<CityBikesVan>(t.Van).Token == t.Token;
    internal bool OwnsVehicle(DistributionTrip trip) => OwnVan(trip);
    internal bool Begin(string id, Entity source, Entity target,bool heavy=false)
    {
        if (_trips.ContainsKey(id) || !Live(source) || !Live(target) || !ReadyVehicle(heavy,out _)) return false;
        var trip = new DistributionTrip { Id = id, Source = source, Target = target, Heavy=heavy, Token = Guid.NewGuid().GetHashCode() };
        _trips.Add(id, trip);
        Queue(trip, false);
        if (trip.Request != Entity.Null) return true;
        // Setup failed before a path request or a vehicle existed. Let the
        // caller undo reservations without reporting a dispatched collector.
        _trips.Remove(id);
        if (CityBikesDiagnostics.Enabled) Mod.Log.Info($"City Bikes dispatch declined before departure: {trip.Error}");
        return false;
    }
    internal bool Route(string id, Entity target, bool optionalPickup = false)
    {
        var t = Get(id);
        if (t == null || !OwnVan(t) || !Live(target) || t.State == 4) return false;
        // A second pickup may have become inaccessible since dispatch. Keep
        // the verified origin and its lane reservation unless the new stop fits.
        var prepared = Entity.Null;
        if (optionalPickup && !SetupLoadingPoint(t, target, out prepared)) return false;
        t.Target = target;
        t.State = 1;
        t.Error = "";
        Queue(t, true, loadingTarget: prepared);
        return true;
    }
#if CITYBIKES_DEVELOPMENT
    // Explicitly armed disposable-city fault probe; never touches an unmarked vehicle.
    internal bool InjectFailure(string id, bool loseVan)
    {
        if(!CityBikesDiagnostics.DevelopmentBuild)return false;
        var t=Get(id); if(t==null || !OwnVan(t)) return false;
        if(loseVan) DeleteAssembly(t);
        Fail(t,loseVan?"Test: owned service van removed":"Test: native route failure"); return true;
    }
#endif
    internal void ShowVehicleName(string id)
    {
        var trip=Get(id);if(trip==null||!OwnVan(trip)||trip.DisplayedName)return;
        World.GetOrCreateSystemManaged<Game.UI.NameSystem>().SetCustomName(trip.Van,DistributionPolicy.VehicleTitle(trip.Heavy));
        trip.DisplayedName=true;
    }
    internal void Remove(string id)
    {
        var t = Get(id); if (t == null) return;
        t.State = 4; DeleteLoadingPoint(t); Delete(t.Request); DeleteAssembly(t); if (Live(t.Van)&&!OwnVan(t)) t.Van=Entity.Null;
    }
    private void Delete(Entity entity) { if (Live(entity)) EntityManager.AddComponent<Deleted>(entity); }
    internal bool HeavyReady => World.GetOrCreateSystemManaged<HeavyCollectorPrefabSystem>().TryGetReady(out _,out _);
    private bool ReadyVehicle(bool heavy,out Entity prefab)
    {
        if(heavy)return World.GetOrCreateSystemManaged<HeavyCollectorPrefabSystem>().TryGetReady(out prefab,out _);
        return _prefabs.TryGetReadyPrefab(out prefab);
    }
    private void DeleteAssembly(DistributionTrip t)
    {
        if(Live(t.Trailer)&&EntityManager.HasComponent<CityBikesTrailer>(t.Trailer)&&EntityManager.GetComponentData<CityBikesTrailer>(t.Trailer).Token==t.Token&&EntityManager.HasComponent<Controller>(t.Trailer)&&
            EntityManager.GetComponentData<Controller>(t.Trailer).m_Controller==t.Van)Delete(t.Trailer);
        if(OwnVan(t))Delete(t.Van);
    }
    private PathfindParameters Parameters(Entity prefab)
    {
        var car = EntityManager.GetComponentData<CarData>(prefab);
        return new PathfindParameters { m_MaxSpeed = car.m_MaxSpeed, m_WalkSpeed = 5.555556f,
            m_Weights = new PathfindWeights(1,1,1,1), m_Methods = PathMethod.Road,
            m_IgnoredRules = VehicleUtils.GetIgnoredPathfindRules(car) };
    }
    private void Queue(DistributionTrip t, bool existing, bool retryObsolete = false, Entity loadingTarget = default)
    {
        if(!ReadyVehicle(t.Heavy,out var vehiclePrefab)){Fail(t,"Collector prefab unavailable");return;}
        if (!retryObsolete)
        {
            t.Started = _simulation.frameIndex;
            t.ArrivalRechecked = false;
        }
        t.ObsoleteRetryUsed = retryObsolete;
        t.EndpointValid = false; t.LoadingAnchor = null;
        if (loadingTarget == Entity.Null && !SetupLoadingPoint(t, t.Target, out loadingTarget))
        {
            RejectLoadingEndpoint(t, "No verified loading stop");
            return;
        }
        t.TargetPosition = EntityManager.GetComponentData<Transform>(t.Target).m_Position;
        // Native building/access-lane targets already identify the connected road.
        // A spatial fallback adds unrelated nearby roads, even when native access succeeded.
        var origin = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = PathMethod.Road,
            m_RoadTypes = RoadTypes.Car, m_Entity = existing ? t.Van : t.Source, m_Value2 = 0 };
        var target = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = PathMethod.Road,
            m_RoadTypes = RoadTypes.Car, m_Entity = loadingTarget, m_Value2 = 0 };
        var queue = _paths.GetQueue(this,64).AsParallelWriter();
        if (existing)
        {
            var lane = EntityManager.GetComponentData<CarCurrentLane>(t.Van);
            var path = EntityManager.GetComponentData<PathOwner>(t.Van);
            var goal = EntityManager.GetComponentData<Target>(t.Van);
            VehicleUtils.SetTarget(ref path, ref goal, t.Target);
            VehicleUtils.ClearEndOfPath(ref lane, EntityManager.GetBuffer<CarNavigationLane>(t.Van));
            VehicleUtils.SetupPathfind(ref lane, ref path, queue, new SetupQueueItem(t.Van, Parameters(vehiclePrefab),origin,target));
            EntityManager.SetComponentData(t.Van,lane); EntityManager.SetComponentData(t.Van,path); EntityManager.SetComponentData(t.Van,goal);
        }
        else
        {
            t.Request = EntityManager.CreateEntity(typeof(PathOwner),typeof(PathInformation));
            EntityManager.AddBuffer<PathElement>(t.Request);
            EntityManager.SetComponentData(t.Request,new PathOwner(PathFlags.Pending));
            queue.Enqueue(new SetupQueueItem(t.Request,Parameters(vehiclePrefab),origin,target));
        }
        _paths.AddQueueWriter(default);
    }
    private bool IsDeliveryStation(Entity station) =>
        EntityManager.HasComponent<Game.Buildings.Building>(station) ||
        (EntityManager.HasComponent<Game.Objects.NetObject>(station) && SidewalkStation.Layout(EntityManager, station,
            World.GetOrCreateSystemManaged<BikeshareStationPrefabSystem>().SidewalkPrefabs()) != null);

    private bool TryStationAccess(Entity station,out Entity road,out float3 access,out float frontDistance,out float width,out float rise)
    {
        road=Entity.Null;access=default;frontDistance=width=-1;rise=float.NaN;
        if (Live(station) && EntityManager.HasComponent<Game.Objects.Attached>(station) &&
            EntityManager.HasComponent<Game.Objects.NetObject>(station) && IsDeliveryStation(station) &&
            EntityManager.HasComponent<Transform>(station))
        {
            var attached = EntityManager.GetComponentData<Game.Objects.Attached>(station);
            var parent = attached.m_Parent;
            if (!Live(parent) || !EntityManager.HasComponent<Curve>(parent) || !EntityManager.HasComponent<Game.Net.Edge>(parent) ||
                !math.isfinite(attached.m_CurvePosition) || attached.m_CurvePosition < 0 || attached.m_CurvePosition > 1) return false;
            var link = EntityManager.GetComponentData<Game.Net.Edge>(parent);
            if (!Live(link.m_Start) || !Live(link.m_End) || !WalkableRoad(parent)) return false;
            var position = EntityManager.GetComponentData<Transform>(station).m_Position;
            access = MathUtils.Position(EntityManager.GetComponentData<Curve>(parent).m_Bezier,attached.m_CurvePosition);
            frontDistance = math.distance(position,access);
            width = RoadWidth(parent);
            rise = position.y-access.y;
            if (!DistributionPolicy.ValidStationAccess(frontDistance,width) || math.abs(rise)>2f) return false;
            road = parent;
            return true;
        }
        if(!Live(station)||!EntityManager.HasComponent<Game.Buildings.Building>(station)||
            !EntityManager.HasComponent<Transform>(station)||!EntityManager.HasComponent<PrefabRef>(station))return false;
        var building=EntityManager.GetComponentData<Game.Buildings.Building>(station);road=building.m_RoadEdge;
        if(!Live(road)||!EntityManager.HasComponent<Curve>(road)||!EntityManager.HasComponent<Game.Net.Edge>(road)||
            !math.isfinite(building.m_CurvePosition)||building.m_CurvePosition<0||building.m_CurvePosition>1)return false;
        var edge=EntityManager.GetComponentData<Game.Net.Edge>(road);
        if(!Live(edge.m_Start)||!Live(edge.m_End))return false;
        access=MathUtils.Position(EntityManager.GetComponentData<Curve>(road).m_Bezier,building.m_CurvePosition);
        var prefab=EntityManager.GetComponentData<PrefabRef>(station).m_Prefab;
        if(!Live(prefab)||!EntityManager.HasComponent<BuildingData>(prefab))return false;
        var front=Game.Buildings.BuildingUtils.CalculateFrontPosition(EntityManager.GetComponentData<Transform>(station),
            EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize.y);
        frontDistance=math.distance(front,access);
        rise=front.y-access.y;
        width = RoadWidth(road);
        return DistributionPolicy.ValidStationAccess(frontDistance,width);
    }
    internal string StationRoadAccess(Entity station, out float distance, out float width, out float walk)
    {
        TryStationAccess(station, out _, out _, out distance, out width, out _);
        walk = -1;
        if (!PlannedStationStop(station, out var stop)) return "none";
        walk = stop.Walk;
        return stop.OnFoot ? "walk" : "direct";
    }

    internal bool StationFitsTruck(Entity station) =>
        PlannedStationStop(station, out var stop) && stop.FitsTruck;

    internal bool CanDispatchFrom(Entity station) =>
        PlannedStationStop(station, out var stop) && !stop.OnFoot;

    // A null tour asks only about permanent access. An empty ID means a proposed new visit.
    internal bool StationHasLoadingStop(Entity station, string? visitingTour = null) =>
        PlannedStationStop(station, out var stop) &&
        (visitingTour == null || LoadingLaneAvailable(Get(visitingTour), stop.Lane));

    private bool StationEndpointValid(DistributionTrip trip, Entity station)
    {
        // Rebuild the entire approach at arrival, including the pedestrian
        // connection. A cached road position cannot authorize a delivery.
        if (!PlannedLoadingEndpoint(trip) || !TryStationLoadingStop(station, out var stop) ||
            stop.Lane != trip.EndpointLane || trip.Heavy && !stop.FitsTruck) return false;
        return DistributionPolicy.ValidLoadingAccess(false, true, stop.Walk + math.distance(trip.Endpoint, stop.Position));
    }

    private bool CaptureEndpoint(DistributionTrip trip, Entity owner)
    {
        var path = EntityManager.GetBuffer<PathElement>(owner);
        trip.EndpointPathLength = path.Length;
        if (path.Length == 0) return false;
        var last = path[path.Length - 1];
        trip.EndpointLane = last.m_Target;
        trip.EndpointInterval = last.m_TargetDelta;
        if (!LoadingGeometry(trip.EndpointLane, trip.EndpointInterval.y, out trip.Endpoint, trip.Heavy)) return false;
        trip.EndpointValid = IsDeliveryStation(trip.Target) ? StationEndpointValid(trip, trip.Target) :
            EntityManager.HasComponent<ParkedCar>(trip.Target) ? PickupAccessProof(trip, trip.Target, out _, out _) :
            EntityManager.HasComponent<CityBikesRecoveryPoint>(trip.Target) && RecoveryAccessProof(trip);
        if (trip.EndpointValid && TryCollectionAnchor(trip.Target, out var anchor) &&
            anchor.RoadLane == trip.EndpointLane && math.distancesq(anchor.Position, trip.Endpoint) < 1f)
            trip.LoadingAnchor = anchor;
        return trip.EndpointValid;
    }

    internal bool Arrived(DistributionTrip trip) => AtPickup(trip, trip.Target);

    // The save contains the owned stop marker, but not the route geometry.
    // Rebuild it only for a van already at the end of its station leg. The
    // usual street watchdog and the service's arrival check still run.
    private bool ResumeStationArrival(DistributionTrip trip)
    {
        if (!OwnVan(trip) || !Live(trip.Target) || !IsDeliveryStation(trip.Target) ||
            !EntityManager.HasComponent<Transform>(trip.Target) ||
            !EntityManager.HasComponent<CarCurrentLane>(trip.Van) ||
            !EntityManager.HasComponent<Target>(trip.Van) || EntityManager.HasComponent<Unspawned>(trip.Van) ||
            !Live(trip.LoadingPoint) || !EntityManager.HasComponent<AccessLane>(trip.LoadingPoint)) return false;

        var current = EntityManager.GetComponentData<CarCurrentLane>(trip.Van);
        var goal = EntityManager.GetComponentData<Target>(trip.Van);
        var stop = EntityManager.GetComponentData<AccessLane>(trip.LoadingPoint);
        if (!DistributionPolicy.CanRecheckStationArrival(trip.State, trip.Spawned, goal.m_Target == trip.Target,
                VehicleUtils.PathEndReached(current), stop.m_CurvePos) ||
            !LoadingLaneAvailable(trip, stop.m_Lane) ||
            !LoadingGeometry(stop.m_Lane, stop.m_CurvePos, out var endpoint, trip.Heavy)) return false;

        trip.TargetPosition = EntityManager.GetComponentData<Transform>(trip.Target).m_Position;
        trip.EndpointLane = stop.m_Lane;
        trip.EndpointInterval = new float2(stop.m_CurvePos);
        trip.Endpoint = endpoint;
        trip.EndpointValid = StationEndpointValid(trip, trip.Target);
        if (!trip.EndpointValid) return false;
        int previous = trip.State;
        trip.State = 2;
        if (Arrived(trip)) return true;
        trip.State = previous;
        trip.EndpointValid = false;
        return false;
    }

    internal bool AtPickup(DistributionTrip trip, Entity target)
    {
        if (trip.State != 2 || !OwnVan(trip) || !Live(target) || !trip.EndpointValid ||
            !EntityManager.HasComponent<CarCurrentLane>(trip.Van) || !EntityManager.HasComponent<PathOwner>(trip.Van) ||
            !EntityManager.HasComponent<Transform>(trip.Van) || !EntityManager.HasComponent<Transform>(target)) return false;
        var lane = EntityManager.GetComponentData<CarCurrentLane>(trip.Van);
        var path = EntityManager.GetComponentData<PathOwner>(trip.Van);
        var position = EntityManager.GetComponentData<Transform>(trip.Van).m_Position;
        if (!VehicleUtils.PathEndReached(lane) ||
            (path.m_State & (PathFlags.Pending | PathFlags.Failed | PathFlags.Stuck | PathFlags.Obsolete)) != 0 ||
            !VehicleAtLoadingEndpoint(trip, lane.m_Lane, position)) return false;
        if (target == trip.Target && math.distance(EntityManager.GetComponentData<Transform>(target).m_Position, trip.TargetPosition) > 1)
            return false;
        if (IsDeliveryStation(target)) return StationEndpointValid(trip, target);
        if (EntityManager.HasComponent<ParkedCar>(target)) return PickupAccessProof(trip, target, out _, out _);
        return target == trip.Target && EntityManager.HasComponent<CityBikesRecoveryPoint>(target) && RecoveryAccessProof(trip);
    }

    internal bool AtStreetLoadingStop(DistributionTrip trip) =>
        trip.State == 2 && OnStreetAtPathEnd(trip);

    internal bool AtRecordedLoadingPoint(DistributionTrip trip)
    {
        if (trip.State != 2 || !trip.EndpointValid || !OwnVan(trip) ||
            !EntityManager.HasComponent<CarCurrentLane>(trip.Van) ||
            !EntityManager.HasComponent<Transform>(trip.Van)) return false;
        var lane = EntityManager.GetComponentData<CarCurrentLane>(trip.Van);
        return VehicleUtils.PathEndReached(lane) && VehicleAtLoadingEndpoint(trip, lane.m_Lane,
            EntityManager.GetComponentData<Transform>(trip.Van).m_Position);
    }

    private bool OnStreetAtPathEnd(DistributionTrip trip)
    {
        if (!EntityManager.HasComponent<CarCurrentLane>(trip.Van)) return false;
        var lane = EntityManager.GetComponentData<CarCurrentLane>(trip.Van);
        if (!VehicleUtils.PathEndReached(lane) || !Live(lane.m_Lane) ||
            !EntityManager.HasComponent<Owner>(lane.m_Lane)) return false;
        var owner = EntityManager.GetComponentData<Owner>(lane.m_Lane).m_Owner;
        return Live(owner) && (EntityManager.HasComponent<Game.Net.Edge>(owner) ||
            EntityManager.HasComponent<Game.Net.Node>(owner));
    }

    private bool RetireVehicleAtUnsafeStop(DistributionTrip trip)
    {
        if (!OwnVan(trip) || !EntityManager.HasComponent<CarCurrentLane>(trip.Van) ||
            !EntityManager.HasComponent<Transform>(trip.Van)) return false;
        var lane = EntityManager.GetComponentData<CarCurrentLane>(trip.Van);
        if (!VehicleUtils.PathEndReached(lane)) return false;
        var position = EntityManager.GetComponentData<Transform>(trip.Van).m_Position;
        if (!math.all(math.isfinite(position))) return false;
        if (Live(lane.m_Lane) && EntityManager.HasComponent<Curve>(lane.m_Lane))
        {
            var curve = EntityManager.GetComponentData<Curve>(lane.m_Lane);
            MathUtils.Distance(curve.m_Bezier, position, out var delta);
            if (OffStreetGeometry(lane.m_Lane, delta, out _, out _, trip.Heavy) ||
                trip.EndpointValid && trip.State == 2 &&
                VehicleAtLoadingEndpoint(trip, lane.m_Lane, position)) return false;
        }
        trip.LastPosition = position;
        trip.LastSample = _simulation.frameIndex;
        // The service retains any manifest at this verified recovery position.
        DeleteAssembly(trip);
        return true;
    }

    private void RejectLoadingEndpoint(DistributionTrip trip, string reason)
    {
        if (RetireVehicleAtUnsafeStop(trip)) reason += "; retired at unsafe stop and preserved cargo for recovery";
        Fail(trip, reason);
    }

    protected override void OnUpdate()
    {
        if(!_prefabs.TryGetReadyPrefab(out _prefab)) return;
        Dependency.Complete(); EntityManager.CompleteAllTrackedJobs();
        RetireLegacyDemonstrators();
        if(_trips.Count==0)return;
        foreach(var t in new List<DistributionTrip>(_trips.Values))
        {
            try { Tick(t); }
            catch(Exception e) { Fail(t,e.GetType().Name+": "+e.Message); Mod.Log.Warn("City Bikes van: "+e); }
        }
    }
    private void RetireLegacyDemonstrators()
    {
        if(_legacyCleaned)return;
        _legacyCleaned=true;
        var probe=World.GetExistingSystemManaged<VanProbeSystem>();
        using var query=EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Car>(),ComponentType.ReadOnly<PrefabRef>(),
            ComponentType.Exclude<CityBikesVan>(),ComponentType.Exclude<Deleted>(),ComponentType.Exclude<Game.Tools.Temp>());
        using var entities=query.ToEntityArray(Allocator.Temp);
        foreach(var entity in entities)
        {
            if((probe!=null&&entity==probe.Van) || EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab!=_prefab)continue;
            // This exact private prefab was used only by the old session-only demonstration.
            // Saved service vans carry CityBikesVan and are excluded, including stranded cargo vans.
            var names=new List<string>();
            using(var types=EntityManager.GetComponentTypes(entity,Allocator.Temp))foreach(var type in types)names.Add(type.GetManagedType().FullName);
            var passengers=EntityManager.HasBuffer<Passenger>(entity)?EntityManager.GetBuffer<Passenger>(entity).Length:-1;
            var owner=EntityManager.HasComponent<Owner>(entity)?ProbeJournal.Key(EntityManager.GetComponentData<Owner>(entity).m_Owner):"none";
            Mod.Log.Info("City Bikes unmarked private van candidate "+ProbeJournal.Key(entity)+" owner="+owner+" passengers="+passengers+" components="+string.Join(",",names));
            if(passengers>0)continue;
            Delete(entity);
            Mod.Log.Info("City Bikes retired an abandoned legacy demonstration van "+ProbeJournal.Key(entity));
        }
    }
    internal string DescribeRouteFailure(DistributionTrip trip)
    {
        // Report geometry before recovery discards the failed transport request.
        // This is observation only; it never relaxes the physical-arrival checks.
        var targetRoad=Entity.Null;var kind="point";
        if(Live(trip.Target)&&IsDeliveryStation(trip.Target))
        {kind="station";TryStationAccess(trip.Target,out targetRoad,out _,out _,out _,out _);}
        else if(Live(trip.Target)&&EntityManager.HasComponent<ParkedCar>(trip.Target))kind="parked bicycle";
        else if(Live(trip.Target)&&EntityManager.HasComponent<CityBikesRecoveryPoint>(trip.Target))kind="stranded cargo";
        if(Live(trip.Target)&&EntityManager.HasComponent<AccessLane>(trip.Target))
            targetRoad=AccessRoad(EntityManager.GetComponentData<AccessLane>(trip.Target).m_Lane);
        var endpointRoad=Live(trip.EndpointLane)?AccessRoad(trip.EndpointLane):Entity.Null;
        var distance=trip.EndpointLane==Entity.Null?-1:math.distance(trip.Endpoint,trip.TargetPosition);
        return FormattableString.Invariant($"{trip.Error}; kind={kind}; vehicleLive={Live(trip.Van)}; source={ProbeJournal.Key(trip.Source)}; target={ProbeJournal.Key(trip.Target)} at=({trip.TargetPosition.x:F2},{trip.TargetPosition.y:F2},{trip.TargetPosition.z:F2}); endpoint={ProbeJournal.Key(trip.EndpointLane)} at=({trip.Endpoint.x:F2},{trip.Endpoint.y:F2},{trip.Endpoint.z:F2}); targetDistance={distance:F2}m; targetRoad={ProbeJournal.Key(targetRoad)}; endpointRoad={ProbeJournal.Key(endpointRoad)}; pathElements={trip.EndpointPathLength}; interval=({trip.EndpointInterval.x:F4},{trip.EndpointInterval.y:F4})");
    }
    private void Fail(DistributionTrip t,string reason)
    { t.State=3; t.Error=reason; DeleteLoadingPoint(t); Delete(t.Request); t.Request=Entity.Null; }
    private void Tick(DistributionTrip t)
    {
        var frame=_simulation.frameIndex;
        if(t.State==4)
        {
            DeleteLoadingPoint(t); Delete(t.Request); DeleteAssembly(t); if (Live(t.Van)&&!OwnVan(t)) t.Van=Entity.Null;
            if(!EntityManager.Exists(t.Request)&&!EntityManager.Exists(t.Van)) _trips.Remove(t.Id);
            return;
        }
        if (Live(t.Van) && !OwnVan(t))
        { t.Van = Entity.Null; Fail(t, "Saved vehicle ownership marker does not match; unrelated entity left untouched"); return; }
        if (t.Reload && ResumeStationArrival(t))
        {
            t.Reload = false;
            if (CityBikesDiagnostics.Enabled)
                Mod.Log.Info($"City Bikes verified saved station arrival: tour={t.Id} vehicle={ProbeJournal.Key(t.Van)} frame={frame}");
        }
        // Existing saves may contain a collector already stopped in a public lane.
        if ((t.Reload || t.State == 2 || t.State == 3) && RetireVehicleAtUnsafeStop(t))
        {
            t.Reload = false;
            Fail(t, "Unsafe loading stop retired; cargo retained for recovery");
            return;
        }
        // Observe every live owned van, including failed paths awaiting retry. Queue never resets this clock.
        if(OwnVan(t) && EntityManager.HasComponent<Transform>(t.Van))
        {
            var observed=EntityManager.GetComponentData<Transform>(t.Van).m_Position;
            if (math.all(math.isfinite(observed)))
            {
                t.StreetDwell.Observe(frame, OnStreetAtPathEnd(t), observed.x, observed.y, observed.z);
                // Keep the original deadline even after queuing the next leg.
                if (t.StreetDwell.Expired(frame, StreetStopLimit, UpdateInterval))
                {
                    t.LastPosition = observed;
                    t.LastSample = frame;
                    DeleteAssembly(t);
                    Fail(t, "Street stop reached its three-minute limit; existing cargo retained for recovery");
                    return;
                }
            }
            var positionKnown=t.Progress.Observe(frame,observed.x,observed.y,observed.z);
            var motionKnown=EntityManager.HasComponent<Moving>(t.Van);
            var speedSquared=motionKnown?math.lengthsq(EntityManager.GetComponentData<Moving>(t.Van).m_Velocity):float.NaN;
            if(t.Progress.Expired(frame,true,positionKnown&&motionKnown,speedSquared))
            {
                t.LastPosition=observed;t.LastSample=frame;
                DeleteAssembly(t);Fail(t,"No physical progress for 30 game minutes; delivery vehicle retired for physical cargo recovery");return;
            }
        }
        if(t.Reload)
        {
            t.Reload=false;
            if(t.State==3) return;
            if(!Live(t.Target)) { Fail(t,"Saved target unavailable");return; }
            if(Live(t.Van)) { t.State=1; Queue(t,true); }
            else if(t.State==0) Queue(t,false);
            else Fail(t,"Saved van unavailable; manifest retained for recovery");
            return;
        }
        if(t.State==2||t.State==3)return;
        if(!Live(t.Target)) { Fail(t,"Target removed");return; }
        if(frame-t.Started>65536)
        {
            var motionKnown=Live(t.Van)&&EntityManager.HasComponent<Moving>(t.Van);
            var speedSquared=motionKnown?math.lengthsq(EntityManager.GetComponentData<Moving>(t.Van).m_Velocity):float.NaN;
            var retire=DistributionPolicy.RetireTimedOutVan(OwnVan(t),motionKnown,speedSquared);
            if(retire) DeleteAssembly(t);
            Fail(t,retire?"Stationary route timeout; owned van retired for physical cargo recovery":"Route timeout");return;
        }
        if(t.State==0)
        {
            if(!Live(t.Request)) { Fail(t,"Path request missing");return; }
            var path=EntityManager.GetComponentData<PathOwner>(t.Request);
            if(VehicleUtils.PathfindFailed(path)) { Fail(t,"No road path");return; }
            if((path.m_State&PathFlags.Pending)!=0)return;
            if((path.m_State&PathFlags.Updated)==0||!CaptureEndpoint(t,t.Request)) { Fail(t,"Route endpoint not associated with target access");return; }
            if(!ReadyVehicle(t.Heavy,out var spawnPrefab)){Fail(t,"Collector prefab unavailable");return;}
            var archetype=EntityManager.GetComponentData<ObjectData>(spawnPrefab).m_Archetype;
            using var array=new NativeArray<Entity>(1,Allocator.Temp); EntityManager.CreateEntity(archetype,array); t.Van=array[0];
            EntityManager.SetComponentData(t.Van,new VanProbeVehicle {SessionToken=t.Token});
            EntityManager.AddComponentData(t.Van,new CityBikesVan {Token=t.Token});
            EntityManager.SetComponentData(t.Van,EntityManager.GetComponentData<Transform>(t.Source));
            EntityManager.SetComponentData(t.Van,new PrefabRef(spawnPrefab));
            var random=new Unity.Mathematics.Random((uint)(t.Token==0?1:t.Token)); EntityManager.SetComponentData(t.Van,new PseudoRandomSeed(ref random));
            EntityManager.AddComponentData(t.Van,new Owner(t.Source)); EntityManager.AddComponentData(t.Van,new TripSource(t.Source));
            EntityManager.AddComponent<Unspawned>(t.Van);
            EntityManager.SetComponentData(t.Van,new Target(t.Target)); EntityManager.SetComponentData(t.Van,new PathOwner(PathFlags.Updated));
            EntityManager.SetComponentData(t.Van,EntityManager.GetComponentData<PathInformation>(t.Request));
            var source=EntityManager.GetBuffer<PathElement>(t.Request); var dest=EntityManager.GetBuffer<PathElement>(t.Van);
            dest.Clear(); for(var i=0;i<source.Length;i++)dest.Add(source[i]);
            var car=EntityManager.GetComponentData<Car>(t.Van);car.m_Flags|=CarFlags.StayOnRoad;EntityManager.SetComponentData(t.Van,car);
            if(t.Heavy)
            {
                if(!World.GetOrCreateSystemManaged<HeavyCollectorPrefabSystem>().TryGetReady(out _,out var trailerPrefab))
                {DeleteAssembly(t);Fail(t,"Trailer prefab unavailable");return;}
                using var trailers=new NativeArray<Entity>(1,Allocator.Temp);
                EntityManager.CreateEntity(EntityManager.GetComponentData<ObjectData>(trailerPrefab).m_Archetype,trailers);t.Trailer=trailers[0];
                EntityManager.SetComponentData(t.Trailer,new PrefabRef(trailerPrefab));
                EntityManager.SetComponentData(t.Trailer,EntityManager.GetComponentData<Transform>(t.Source));
                EntityManager.SetComponentData(t.Trailer,new Controller(t.Van));
                EntityManager.SetComponentData(t.Trailer,new PseudoRandomSeed(ref random));
                EntityManager.SetComponentData(t.Trailer,new VanProbeVehicle {SessionToken=t.Token});
                EntityManager.AddComponentData(t.Trailer,new CityBikesTrailer {Token=t.Token});
                EntityManager.AddComponentData(t.Trailer,new TripSource(t.Source));EntityManager.AddComponent<Unspawned>(t.Trailer);
                var layout=EntityManager.HasBuffer<LayoutElement>(t.Van)?EntityManager.GetBuffer<LayoutElement>(t.Van):EntityManager.AddBuffer<LayoutElement>(t.Van);
                layout.Clear();layout.Add(new LayoutElement(t.Van));layout.Add(new LayoutElement(t.Trailer));
            }
            Delete(t.Request);t.Request=Entity.Null;t.State=1;return;
        }
        if(!Live(t.Van)) { DeleteAssembly(t);Fail(t,"Van disappeared");return; }
        if(EntityManager.HasComponent<Created>(t.Van)||EntityManager.HasComponent<TripSource>(t.Van))return;
        var owner=EntityManager.GetComponentData<PathOwner>(t.Van);
        var current=EntityManager.GetComponentData<CarCurrentLane>(t.Van);
        if(VehicleUtils.PathfindFailed(owner))
        {
            // Native postal AI retires a Stuck car rather than resubmitting its latched flag.
            // Our manifest remains at LastPosition and is recovered by another physical van.
            if(VehicleUtils.IsStuck(owner)) DeleteAssembly(t);
            Fail(t,VehicleUtils.IsStuck(owner)?"Native vehicle stuck; cargo retained for roadside recovery":"Native path failed");return;
        }
        if ((owner.m_State & (PathFlags.Obsolete | PathFlags.DivertObsolete | PathFlags.CachedObsolete)) != 0)
        {
            // A freshly spawned car can lose its precomputed path before moving.
            // Ask native routing once from the live car, preserving the stop and all claims.
            var action = DistributionPolicy.ObsoleteRoute((owner.m_State & PathFlags.Pending) != 0,
                VehicleUtils.RequireNewPath(owner), t.ObsoleteRetryUsed, VehicleUtils.PathEndReached(current));
            if (action == ObsoleteRouteAction.Wait) return;
            if (action == ObsoleteRouteAction.Replan)
            {
                Queue(t, existing: true, retryObsolete: true);
                if (CityBikesDiagnostics.Enabled && t.State == 1)
                    Mod.Log.Info($"City Bikes replanned obsolete route: tour={t.Id} target={ProbeJournal.Key(t.Target)} frame={frame}");
                return;
            }
            Fail(t,"Native path obsolete");
            return;
        }
        // Native SetupPathfind preserves Updated while setting Pending. The buffer may
        // still describe the previous destination until the replacement result arrives.
        if((owner.m_State&(PathFlags.Updated|PathFlags.Pending))==(PathFlags.Updated|PathFlags.Pending))
            DeferredPendingUpdates++;
        if((owner.m_State&(PathFlags.Updated|PathFlags.Pending))==PathFlags.Updated)
        {
            if(!CaptureEndpoint(t,t.Van)) { RejectLoadingEndpoint(t,"Updated path did not end at the designated loading stop");return; }
            VehicleUtils.ResetUpdatedPath(ref owner);
            PathUtils.ResetPath(ref current,EntityManager.GetBuffer<PathElement>(t.Van),GetComponentLookup<SlaveLane>(true),GetComponentLookup<Owner>(true),GetBufferLookup<Game.Net.SubLane>(true));
            current.m_LaneFlags &= ~Game.Vehicles.CarLaneFlags.Checked;
            EntityManager.SetComponentData(t.Van,owner);EntityManager.SetComponentData(t.Van,current);
        }
        using(var commands=new EntityCommandBuffer(Allocator.Temp))
        {VehicleUtils.CheckUnspawned(0,t.Van,current,EntityManager.HasComponent<Unspawned>(t.Van),commands.AsParallelWriter());commands.Playback(EntityManager);}
        if(EntityManager.HasComponent<Unspawned>(t.Van))return;
        var position=EntityManager.GetComponentData<Transform>(t.Van).m_Position;
        if(t.Spawned)
        {
            var delta=math.distance(position,t.LastPosition);
            if(!math.isfinite(delta)||delta>500) {Fail(t,"Movement discontinuity");return;}
            t.Distance+=delta;
        }
        t.Spawned=true;t.LastPosition=position;t.LastSample=frame;
        if(VehicleUtils.PathEndReached(current)&&(owner.m_State&PathFlags.Pending)==0)
        {
            // Native navigation extends a same-lane path in place. EndReached
            // can still refer to the preceding stop even after EndOfPath is set
            // for the new leg. Clear only that stale signal, once. Keep the
            // native route and both the street and no-progress deadlines.
            var gap = math.distance(position, t.Endpoint);
            if (t.EndpointValid && DistributionPolicy.RecheckSameLaneEnd(t.EndpointPathLength,
                current.m_Lane == t.EndpointLane, t.ArrivalRechecked, gap,
                t.EndpointInterval.x, t.EndpointInterval.y, current.m_CurvePosition.x))
            {
                t.ArrivalRechecked = true;
                current.m_LaneFlags &= ~Game.Vehicles.CarLaneFlags.EndReached;
                EntityManager.SetComponentData(t.Van, current);
                if (CityBikesDiagnostics.Enabled)
                    Mod.Log.Info(FormattableString.Invariant($"City Bikes rechecking same-lane arrival: tour={t.Id} gap={gap:F2}m frame={frame}"));
                return;
            }
            t.State=2;
            if (!Arrived(t))
            {
                var reason = "Arrived outside verified loading stop";
                if (CityBikesDiagnostics.Enabled)
                    reason += FormattableString.Invariant($"; actualLane={ProbeJournal.Key(current.m_Lane)}; gap={gap:F2}m; validEndpoint={t.EndpointValid}");
                RejectLoadingEndpoint(t, reason);
            }
            else if (CityBikesDiagnostics.Enabled && t.ArrivalRechecked)
            {
                Mod.Log.Info(FormattableString.Invariant($"City Bikes verified same-lane arrival: tour={t.Id} gap={gap:F2}m frame={frame}"));
            }
            else if (CityBikesDiagnostics.Enabled && current.m_Lane != t.EndpointLane)
            {
                Mod.Log.Info(FormattableString.Invariant($"City Bikes verified curb arrival: tour={t.Id} lane={ProbeJournal.Key(current.m_Lane)} master={ProbeJournal.Key(t.EndpointLane)} gap={gap:F2}m"));
            }
        }
    }
    public void Serialize<TWriter>(TWriter w) where TWriter:IWriter
    {
        w.Write(4);w.Write(_trips.Count);
        foreach(var t in _trips.Values)
        {
            w.Write(t.Id);w.Write(t.Error);w.Write(t.Source);w.Write(t.Target);w.Write(t.Van);w.Write(t.Token);
            w.Write(t.State);w.Write(t.Distance);w.Write(t.LastPosition);w.Write(t.Spawned);
            w.Write(t.Progress.Known);w.Write(t.Progress.Frame);w.Write(new float3(t.Progress.X,t.Progress.Y,t.Progress.Z));
            w.Write(t.Heavy);w.Write(t.Trailer);w.Write(t.LoadingPoint);
        }
    }
    public void Deserialize<TReader>(TReader r) where TReader:IReader
    {
        _trips.Clear();_recoveryLaneRetry.Clear();_cargoWitnesses.Clear();r.Read(out int schema);if(schema<1||schema>4)throw new InvalidOperationException("Unsupported van schema");
        r.Read(out int count);if(count<0||count>256)throw new InvalidOperationException("Invalid van count");
        for(var n=0;n<count;n++)
        {
            var t=new DistributionTrip();r.Read(out t.Id);r.Read(out t.Error);r.Read(out t.Source);r.Read(out t.Target);r.Read(out t.Van);r.Read(out t.Token);
            r.Read(out t.State);r.Read(out t.Distance);r.Read(out t.LastPosition);r.Read(out t.Spawned);
            if(schema>=2){r.Read(out bool known);r.Read(out uint progressFrame);r.Read(out float3 anchor);t.Progress.Restore(known,progressFrame,anchor.x,anchor.y,anchor.z);}
            if(schema>=3){r.Read(out t.Heavy);r.Read(out t.Trailer);}
            if(schema>=4)r.Read(out t.LoadingPoint);
            t.Reload=true;_trips.Add(t.Id,t);
        }
    }
}
