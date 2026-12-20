using System;
using Game;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.SceneFlow;
using Game.Simulation;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using CarLaneFlags = Game.Vehicles.CarLaneFlags;
using PersonalCar = Game.Vehicles.PersonalCar;
using Transform = Game.Objects.Transform;

namespace Bikeshareprototype;

// PersonalCarAI processes just one UpdateFrame per tick. Look at that same slice
// before a dismount can discard an unparkable bicycle. Never rescan the parked fleet.
public sealed partial class InterruptedRentalSystem : GameSystemBase
{
    private EntityQuery _moving;
    private SimulationSystem _simulation = null!;
    private BikeshareProbeSystem _service = null!;

    protected override void OnCreate()
    {
        base.OnCreate();
        _simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
        _service = World.GetOrCreateSystemManaged<BikeshareProbeSystem>();
        _moving = GetEntityQuery(ComponentType.ReadOnly<Bicycle>(), ComponentType.ReadOnly<PersonalCar>(),
            ComponentType.ReadOnly<CarCurrentLane>(), ComponentType.ReadOnly<PathOwner>(),
            ComponentType.ReadOnly<UpdateFrame>(), ComponentType.ReadOnly<Moving>(),
            ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>(),
            ComponentType.Exclude<TripSource>(), ComponentType.Exclude<OutOfControl>(),
            ComponentType.Exclude<Destroyed>(), ComponentType.Exclude<ParkedCar>(),
            ComponentType.Exclude<FixParkingLocation>(), ComponentType.Exclude<LayoutElement>());
        RequireForUpdate(_moving);
    }

    public override int GetUpdateInterval(SystemUpdatePhase phase) => 1;

    protected override void OnUpdate()
    {
        if (GameManager.instance.gameMode != GameMode.Game || !_service.HasRiders) return;
        _moving.ResetFilter();
        _moving.SetSharedComponentFilter(new UpdateFrame(_simulation.frameIndex % 16));
        using var cars = _moving.ToComponentDataArray<PersonalCar>(Allocator.Temp);
        for (var i = 0; i < cars.Length; i++)
        {
            if (!_service.IsRentalDismount(cars[i])) continue;
            // Snapshot the matching entities only on a rental dismount. Parking
            // changes archetypes, so do not retain chunk views during recovery.
            using var bikes = _moving.ToEntityArray(Allocator.Temp);
            for (; i < cars.Length; i++)
            {
                if (!_service.IsRentalDismount(cars[i])) continue;
                try { _service.TryParkAfterDismount(bikes[i], cars[i]); }
                catch (Exception error) { Mod.Log.Error(error, "Could not secure an interrupted rental."); }
            }
            break;
        }
    }
}

public partial class BikeshareProbeSystem
{
    internal bool HasRiders => !_faulted && _rentalByCitizen.Count != 0;

    private bool IsActiveRide(ProviderLease lease) =>
        lease.ServiceState == 0 && lease.Rented && !lease.Returning && !lease.StationStock &&
        !lease.PlacementPending && !lease.NativeRecoveryPickup && !IsCustodyProbeHeld(lease) &&
        lease.Station.Inventory.State(lease.Id) == 1;

    private bool BorrowerOwns(ProviderLease lease) =>
        EntityManager.HasComponent<BicycleOwner>(lease.Citizen) &&
        EntityManager.IsComponentEnabled<BicycleOwner>(lease.Citizen) &&
        EntityManager.GetComponentData<BicycleOwner>(lease.Citizen).m_Bicycle == lease.Bike;

    private bool StillAboard(ProviderLease lease)
    {
        var actor = LeaseActor(lease);
        if (actor == Entity.Null || !EntityManager.HasComponent<CurrentVehicle>(actor)) return false;
        var link = EntityManager.GetComponentData<CurrentVehicle>(actor);
        if (link.m_Vehicle != lease.Bike) return false;
        if (!EntityManager.HasComponent<Game.Creatures.Resident>(actor)) return true;
        var resident = EntityManager.GetComponentData<Game.Creatures.Resident>(actor);
        return !InterruptedRentalPolicy.MayIgnoreVehicleLink(
            (link.m_Flags & CreatureVehicleFlags.Exiting) != 0, (resident.m_Flags & ResidentFlags.InVehicle) != 0,
            resident.m_Citizen == lease.Citizen, EntityManager.HasBuffer<Passenger>(lease.Bike)
                ? EntityManager.GetBuffer<Passenger>(lease.Bike, true).Length : -1);
    }

    internal bool IsRentalDismount(PersonalCar car) =>
        (car.m_State & ~PersonalCarFlags.HomeTarget) == PersonalCarFlags.Disembarking &&
        _rentalByCitizen.ContainsKey(car.m_Keeper);

    internal void TryParkAfterDismount(Entity bike, PersonalCar car)
    {
        if (!_rentalByCitizen.TryGetValue(car.m_Keeper, out var lease) || lease.Bike != bike ||
            lease.Citizen != car.m_Keeper || !Live(lease.Citizen) || !EntityManager.HasComponent<Transform>(bike)) return;

        var lane = EntityManager.GetComponentData<CarCurrentLane>(bike);
        if (!Live(lane.m_Lane)) return;
        var path = EntityManager.GetComponentData<PathOwner>(bike);
        // A completed path can end directly on a destination transform. With
        // no parking or garage lane, native ParkCar deletes even a bicycle
        // whose path never failed. Keep ordinary parking fully native.
        var failed = VehicleUtils.PathfindFailed(path);
        var wouldDelete = failed || InterruptedRentalPolicy.UnparkableEndpoint(
            VehicleUtils.PathEndReached(lane), (path.m_State & PathFlags.Obsolete) != 0,
            EntityManager.HasComponent<Game.Net.ParkingLane>(lane.m_Lane),
            EntityManager.HasComponent<GarageLane>(lane.m_Lane));
        if (!wouldDelete) return;
        var count = EntityManager.HasBuffer<Passenger>(bike) ? EntityManager.GetBuffer<Passenger>(bike, true).Length : -1;
        var reached = (lane.m_LaneFlags & CarLaneFlags.ParkingSpace) != 0 &&
            (lane.m_LaneFlags & (CarLaneFlags.Validated | CarLaneFlags.EndReached)) != 0;
        var legal = reached && ValidReturnParking(lane.m_Lane);
        var atGarage = legal && EntityManager.HasComponent<GarageLane>(lane.m_Lane);
        if (atGarage)
        {
            var garage = EntityManager.GetComponentData<GarageLane>(lane.m_Lane);
            var connection = EntityManager.GetComponentData<Game.Net.ConnectionLane>(lane.m_Lane);
            if ((connection.m_Flags & ConnectionLaneFlags.Outside) != 0) return;
            legal = garage.m_VehicleCount < garage.m_VehicleCapacity;
        }
        // An indoor bicycle is unspawned even when it has reached the actual
        // parking connection. A full garage may still have a rack nearby.
        var position = Position(bike);
        var verifiedPosition = math.all(math.isfinite(position)) &&
            (!EntityManager.HasComponent<Unspawned>(bike) || atGarage && CloseToGarage(lane.m_Lane, position));
        var decision = InterruptedRentalPolicy.Parking(IsActiveRide(lease), BorrowerOwns(lease),
            !StillAboard(lease), count, wouldDelete,
            lane.m_ChangeLane != Entity.Null || (path.m_State & (PathFlags.Pending | PathFlags.Updated)) != 0,
            reached, legal, verifiedPosition);
        if (decision == InterruptedParking.None) return;

        if (decision == InterruptedParking.Finish)
        {
            // The rider is already off at an actual parking space. Only the error
            // bits make PersonalCarAI request deletion instead of normal parking.
            path.m_State &= ~(PathFlags.Failed | PathFlags.Stuck);
            EntityManager.SetComponentData(bike, path);
        }
        else
        {
            RequestSurfaceParking(bike, car, lane.m_Lane);
        }
        lease.ParkingCheck = decision;
        ServiceEvent("rental_parking_requested", null, lease, decision == InterruptedParking.Finish ?
            "Empty rental at a valid space after a route failure." :
            failed ? "Empty rental needs a native bicycle space at dismount." : "Completed route ended without a parking lane.");
    }

    private void RequestSurfaceParking(Entity bike, PersonalCar car, Entity oldLane)
    {
        // Same moving-to-parked transition as the game. FixParkingLocation
        // unregisters the old lane and searches from the bike's transform.
        // Both callers must first verify an empty passenger buffer.
        car.m_State &= ~(PersonalCarFlags.Transporting | PersonalCarFlags.Boarding | PersonalCarFlags.Disembarking);
        EntityManager.SetComponentData(bike, car);
        EntityManager.RemoveComponent(bike, MovingBikeComponents);
        EntityManager.AddComponent(bike, ParkedBikeComponents);
        EntityManager.SetComponentData(bike, new ParkedCar(Entity.Null, 0f));
        EntityManager.SetComponentData(bike, new FixParkingLocation(oldLane, bike));
    }

    private static readonly ComponentTypeSet MovingBikeComponents = new ComponentTypeSet(new[]
    {
        ComponentType.ReadWrite<Moving>(), ComponentType.ReadWrite<TransformFrame>(),
        ComponentType.ReadWrite<Game.Rendering.InterpolatedTransform>(), ComponentType.ReadWrite<Game.Rendering.Swaying>(),
        ComponentType.ReadWrite<CarNavigation>(), ComponentType.ReadWrite<CarNavigationLane>(),
        ComponentType.ReadWrite<CarCurrentLane>(), ComponentType.ReadWrite<PathOwner>(),
        ComponentType.ReadWrite<Target>(), ComponentType.ReadWrite<Blocker>(), ComponentType.ReadWrite<PathElement>()
    });
    private static readonly ComponentTypeSet ParkedBikeComponents = new ComponentTypeSet(
        ComponentType.ReadWrite<ParkedCar>(), ComponentType.ReadWrite<Stopped>(),
        ComponentType.ReadWrite<Updated>(), ComponentType.ReadWrite<FixParkingLocation>());

    private Entity ParkingKeeper(ProviderLease lease)
    {
        if (!IsActiveRide(lease)) return Entity.Null;
        if (Live(lease.Citizen)) return BorrowerOwns(lease) ? lease.Citizen : Entity.Null;
        return !Live(lease.Actor) && HasDepartureCustody(lease) ? lease.Custodian : Entity.Null;
    }

    private void ObserveInterruptedParking(ProviderLease lease)
    {
        var bike = lease.Bike;
        if (!Live(bike) || EntityManager.HasComponent<FixParkingLocation>(bike) ||
            !EntityManager.HasComponent<ParkedCar>(bike)) return;
        var lane = EntityManager.GetComponentData<ParkedCar>(bike).m_Lane;
        var keeper = ParkingKeeper(lease);
        var valid = keeper != Entity.Null && ValidReturnParking(lane) &&
            EntityManager.HasComponent<PersonalCar>(bike) && EntityManager.GetComponentData<PersonalCar>(bike).m_Keeper == keeper &&
            EntityManager.HasBuffer<Passenger>(bike) && EntityManager.GetBuffer<Passenger>(bike, true).Length == 0;
        if (!valid && keeper != Entity.Null && lease.ParkingCheck == InterruptedParking.Search &&
            TryNearbyGarage(lease, lane, keeper)) return;
        RecordParkingOutcome(lease, valid, keeper == lease.Custodian);
    }

    private void RecordParkingOutcome(ProviderLease lease, bool valid, bool departing)
    {
        lease.ParkingCheck = InterruptedParking.None;
        ServiceEvent(valid ? "rental_reparked" : "rental_parking_failed", null, lease,
            !valid ? "No verified space or keeper pairing after native parking." :
            departing ? "Same bike legally parked at borrower removal." :
            "Same bike legally parked, still reserved to its borrower.");
    }
}
