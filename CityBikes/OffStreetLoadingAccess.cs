using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Routes;
using Transform = Game.Objects.Transform;
using Unity.Entities;
using Unity.Mathematics;

namespace Bikeshareprototype;

public partial class DistributionVanSystem
{
    // Reserve room for the complete tractor and trailer and keep both ends clear of the road.
    private const float LoadingClearance = DistributionPolicy.LoadingClearance;
    private const float EndpointTolerance = DistributionPolicy.LoadingEndpointTolerance;

    private float RoadWidth(Entity road)
    {
        if (EntityManager.HasComponent<Composition>(road))
        {
            var composition = EntityManager.GetComponentData<Composition>(road).m_Edge;
            if (Live(composition) && EntityManager.HasComponent<NetCompositionData>(composition))
                return EntityManager.GetComponentData<NetCompositionData>(composition).m_Width;
        }
        if (EntityManager.HasComponent<PrefabRef>(road))
        {
            var prefab = EntityManager.GetComponentData<PrefabRef>(road).m_Prefab;
            if (Live(prefab) && EntityManager.HasComponent<NetGeometryData>(prefab))
                return EntityManager.GetComponentData<NetGeometryData>(prefab).m_DefaultWidth;
        }
        return -1;
    }

    private bool PermitsCars(Entity lane)
    {
        if (EntityManager.HasComponent<Game.Net.ConnectionLane>(lane))
            return (EntityManager.GetComponentData<Game.Net.ConnectionLane>(lane).m_RoadTypes & RoadTypes.Car) != 0;
        if (!EntityManager.HasComponent<PrefabRef>(lane)) return false;
        var prefab = EntityManager.GetComponentData<PrefabRef>(lane).m_Prefab;
        return Live(prefab) && EntityManager.HasComponent<CarLaneData>(prefab) &&
            (EntityManager.GetComponentData<CarLaneData>(prefab).m_RoadTypes & RoadTypes.Car) != 0;
    }

    private bool OffStreetGeometry(Entity lane, float delta, out Entity road, out float3 point, bool heavy = false)
    {
        road = Entity.Null;
        point = default;
        if (!LoadingLane(lane) || EntityManager.HasComponent<SlaveLane>(lane) ||
            !EntityManager.HasComponent<Owner>(lane) || !math.isfinite(delta) || delta < 0 || delta > 1) return false;
        if (!PermitsCars(lane)) return false;
        var building = EntityManager.GetComponentData<Owner>(lane).m_Owner;
        if (!Live(building) || !EntityManager.HasComponent<Building>(building) ||
            EntityManager.HasComponent<Game.Tools.Temp>(building) || !EntityManager.HasBuffer<Game.Net.SubLane>(building)) return false;
        road = EntityManager.GetComponentData<Building>(building).m_RoadEdge;
        if (!Live(road) || !EntityManager.HasComponent<Edge>(road) || !EntityManager.HasComponent<Curve>(road) ||
            !WalkableRoad(road)) return false;
        var laneCurve = EntityManager.GetComponentData<Curve>(lane).m_Bezier;
        point = MathUtils.Position(laneCurve, delta);
        if (!math.all(math.isfinite(point))) return false;
        if (!DistributionPolicy.ValidOffStreetStop(true, DistanceToStreet(road, point), RoadWidth(road),
                MathUtils.Length(laneCurve, new Bounds1(0, delta)), MathUtils.Length(laneCurve, new Bounds1(delta, 1)), heavy))
            return false;
        var edge = EntityManager.GetComponentData<Edge>(road);
        return ClearsJunctionStreets(edge.m_Start, road, point, heavy) && ClearsJunctionStreets(edge.m_End, road, point, heavy);
    }

    private float DistanceToStreet(Entity street, float3 point)
    {
        var curve = EntityManager.GetComponentData<Curve>(street).m_Bezier;
        // Work in plan view so elevation cannot be mistaken for street clearance.
        var horizontal = new float3(1, 0, 1);
        var flat = new Bezier4x3(curve.a * horizontal, curve.b * horizontal, curve.c * horizontal, curve.d * horizontal);
        return MathUtils.Distance(flat, point * horizontal, out _);
    }

    private bool ClearsJunctionStreets(Entity node, Entity accessRoad, float3 point, bool heavy)
    {
        if (!Live(node) || !EntityManager.HasBuffer<ConnectedEdge>(node)) return false;
        var clearance = heavy ? DistributionPolicy.TruckLoadingClearance : DistributionPolicy.LoadingClearance;
        foreach (var connection in EntityManager.GetBuffer<ConnectedEdge>(node, true))
        {
            var street = connection.m_Edge;
            if (street == accessRoad || !Live(street) || !EntityManager.HasComponent<Game.Net.Road>(street)) continue;
            if (!EntityManager.HasComponent<Curve>(street)) return false;
            var width = RoadWidth(street);
            if (!math.isfinite(width) || width <= 0 || !(DistanceToStreet(street, point) >= width / 2 + clearance)) return false;
        }
        return true;
    }

    private void ConsiderBuildingLoading(Entity building, Entity road, float3 entry, float walked, ref LoadingStop best)
    {
        if (!Live(building) || !EntityManager.HasBuffer<Game.Net.SubLane>(building)) return;
        foreach (var sub in EntityManager.GetBuffer<Game.Net.SubLane>(building, true))
        {
            var lane = sub.m_SubLane;
            if (Live(lane) && EntityManager.HasComponent<Curve>(lane) &&
                EntityManager.GetComponentData<Curve>(lane).m_Length >= LoadingClearance * 2 &&
                OffStreetGeometry(lane, .5f, out var connectedRoad, out var point) && connectedRoad == road)
            {
                var walk = walked + math.distance(entry, point);
                if (!DistributionPolicy.ValidLoadingAccess(false, true, walk)) continue;
                var fitsTruck = OffStreetGeometry(lane, .5f, out _, out _, heavy: true);
                // A close van-only lane must not hide a usable bay from a truck.
                if (best.FitsTruck && !fitsTruck || best.FitsTruck == fitsTruck && walk >= best.Walk) continue;
                best = new LoadingStop { Road = road, Lane = lane, Delta = .5f, Position = point, Walk = walk, FitsTruck = fitsTruck };
            }
        }
    }

    private void ConsiderLinkedCarParks(Entity road, float3 entry, float walked, ref LoadingStop best)
    {
        if (!Live(road) || !EntityManager.HasBuffer<ConnectedBuilding>(road)) return;
        foreach (var link in EntityManager.GetBuffer<ConnectedBuilding>(road, true))
        {
            var building = link.m_Building;
            if (!Live(building) || !EntityManager.HasComponent<PrefabRef>(building)) continue;
            var prefab = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            if (!Live(prefab) || !EntityManager.HasComponent<ParkingFacilityData>(prefab) ||
                (EntityManager.GetComponentData<ParkingFacilityData>(prefab).m_RoadTypes & RoadTypes.Car) == 0) continue;
            ConsiderBuildingLoading(building, road, entry, walked, ref best);
        }
    }

    private readonly Dictionary<Entity, LoadingStop> _stationStops = new Dictionary<Entity, LoadingStop>();
    private uint _stationStopsFrame;

    // All planners in one simulation tick see the same geometry. Lane
    // occupancy is checked separately on every reservation.
    private bool PlannedStationStop(Entity station, out LoadingStop stop)
    {
        if (_stationStopsFrame != _simulation.frameIndex)
        {
            _stationStops.Clear();
            _stationStopsFrame = _simulation.frameIndex;
        }
        if (!_stationStops.TryGetValue(station, out stop))
        {
            TryStationLoadingStop(station, out stop);
            _stationStops[station] = stop;
        }
        return stop.Lane != Entity.Null;
    }

    private bool CanWalkFromStation(Entity station, Entity road, float front, float width, float rise)
    {
        if (!Live(road) || !WalkableRoad(road) || !EntityManager.HasBuffer<ConnectedBuilding>(road)) return false;
        foreach (var connection in EntityManager.GetBuffer<ConnectedBuilding>(road, true))
            if (connection.m_Building == station)
                return DistributionPolicy.ValidStationWalk(front, width, rise, true);
        return false;
    }

    private bool TryStationLoadingStop(Entity station, out LoadingStop stop)
    {
        stop = new LoadingStop { Walk = float.PositiveInfinity };
        var direct = TryStationAccess(station, out var road, out var access, out var front, out var width, out var rise);
        if (!Live(road) || EntityManager.HasComponent<Game.Tools.Temp>(road) ||
            EntityManager.HasComponent<Game.Tools.Temp>(station)) return false;
        if (!direct && !CanWalkFromStation(station, road, front, width, rise)) return false;
        var approach = direct ? 0 : front;
        ConsiderBuildingLoading(station, road, access, approach, ref stop);
        ConsiderLinkedCarParks(road, access, approach, ref stop);
        // Planning and arrival share one stop. A van-only bay must not hide
        // a connected curb that both vehicle sizes can use.
        if (!stop.FitsTruck)
        {
            var curb = new LoadingStop { Walk = float.PositiveInfinity };
            ConsiderCurbLoadingRoad(road, access, approach, ref curb);
            if (curb.Lane != Entity.Null) stop = curb;
        }
        if (stop.Lane != Entity.Null)
        {
            stop.OnFoot = !direct;
            return true;
        }
        // A pedestrian street can be served from a connected local street.
        // Follow shared nodes only, including the station setback in the walk.
        if (direct && !CanWalkFromStation(station, road, front, width, rise)) return false;
        FindLinkedLoadingStop(road, access, ref stop, verifyFailure: true, approach: front, station: true);
        stop.OnFoot = true;
        return stop.Lane != Entity.Null;
    }

    // A van may use a local street edge for a short transfer. Nodes, junction
    // connectors and highways are never service endpoints.
    private bool CurbLoadingGeometry(Entity lane, float delta, out Entity road, out float3 point, bool driveLane = false)
    {
        road = Entity.Null;
        point = default;
        if (!LoadingLane(lane) || (!driveLane && EntityManager.HasComponent<SlaveLane>(lane)) ||
            !EntityManager.HasComponent<Owner>(lane) || !PermitsCars(lane) || !math.isfinite(delta)) return false;
        road = EntityManager.GetComponentData<Owner>(lane).m_Owner;
        if (!Live(road) || !EntityManager.HasComponent<Game.Net.Road>(road) || !WalkableRoad(road)) return false;
        var curve = EntityManager.GetComponentData<Curve>(lane);
        if (!math.isfinite(curve.m_Length) || curve.m_Length < 8f) return false;
        var margin = math.min(.25f, 8f / curve.m_Length);
        // Native route endpoints may round the exact requested curve position.
        if (delta < margin - .001f || delta > 1f - margin + .001f) return false;
        point = MathUtils.Position(curve.m_Bezier, delta);
        return math.all(math.isfinite(point));
    }

    private bool LoadingGeometry(Entity lane, float delta, out float3 point, bool heavy) =>
        OffStreetGeometry(lane, delta, out _, out point, heavy) ||
        CurbLoadingGeometry(lane, delta, out _, out point);

    private bool PlannedLoadingEndpoint(DistributionTrip trip)
    {
        if (!Live(trip.LoadingPoint) || !EntityManager.HasComponent<CityBikesLoadingPoint>(trip.LoadingPoint) ||
            !EntityManager.HasComponent<Transform>(trip.LoadingPoint) ||
            EntityManager.GetComponentData<CityBikesLoadingPoint>(trip.LoadingPoint).Token != trip.Token ||
            !EntityManager.HasComponent<AccessLane>(trip.LoadingPoint)) return false;
        var access = EntityManager.GetComponentData<AccessLane>(trip.LoadingPoint);
        return access.m_Lane == trip.EndpointLane &&
            LoadingGeometry(trip.EndpointLane, trip.EndpointInterval.y, out var position, trip.Heavy) &&
            math.distance(position, EntityManager.GetComponentData<Transform>(trip.LoadingPoint).m_Position) <= EndpointTolerance;
    }

    private bool VehicleAtLoadingEndpoint(DistributionTrip trip, Entity lane, float3 position)
    {
        var gap = math.distance(position, trip.Endpoint);
        var delta = trip.EndpointInterval.y;
        if (trip.EndpointLane == lane)
            return DistributionPolicy.ValidLoadingArrival(true, gap) && LoadingGeometry(lane, delta, out _, trip.Heavy);

        // Native paths can end on the master while CarCurrentLane names the physical drive lane.
        // Follow the same owner/index mapping as PathUtils.GetMasterLane, checking stale indices first.
        if (!Live(lane) || !EntityManager.HasComponent<SlaveLane>(lane) ||
            !Live(trip.EndpointLane) || !EntityManager.HasComponent<MasterLane>(trip.EndpointLane) ||
            !CurbLoadingGeometry(trip.EndpointLane, delta, out var plannedRoad, out _) ||
            !CurbLoadingGeometry(lane, delta, out var actualRoad, out var drivePoint, driveLane: true)) return false;
        var lanes = EntityManager.GetBuffer<Game.Net.SubLane>(actualRoad, true);
        var master = EntityManager.GetComponentData<SlaveLane>(lane).m_MasterIndex;
        var linked = master < lanes.Length && lanes[master].m_SubLane == trip.EndpointLane;
        return DistributionPolicy.ValidCurbArrival(linked, actualRoad == plannedRoad, gap,
            math.distance(position, drivePoint));
    }
}
