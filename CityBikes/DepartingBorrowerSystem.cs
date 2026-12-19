using System;
using Game;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.SceneFlow;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;
using PersonalCar = Game.Vehicles.PersonalCar;

namespace Bikeshareprototype;

// The game's removal job deletes a citizen's enabled personal bicycle in
// the same pass as the citizen. Only actual deletions are final departures.
public sealed partial class DepartingBorrowerSystem : GameSystemBase
{
    private EntityQuery _departures;
    private BikeshareProbeSystem _service = null!;

    protected override void OnCreate()
    {
        base.OnCreate();
        _service = World.GetOrCreateSystemManaged<BikeshareProbeSystem>();
        _departures = GetEntityQuery(new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<Deleted>() },
            Any = new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<Household>() },
            None = new[] { ComponentType.ReadOnly<Game.Tools.Temp>() }
        });
        RequireForUpdate(_departures);
    }

    protected override void OnUpdate()
    {
        if (GameManager.instance.gameMode != GameMode.Game || !_service.HasRiders) return;
        using var departures = _departures.ToEntityArray(Allocator.Temp);
        foreach (var departure in departures)
        {
            try
            {
                if (EntityManager.HasComponent<Citizen>(departure))
                    _service.TryKeepDepartingRental(departure, Entity.Null);
                else if (EntityManager.HasBuffer<HouseholdCitizen>(departure))
                {
                    // Custody changes can invalidate a household's buffer view.
                    using var members = EntityManager.GetBuffer<HouseholdCitizen>(departure, true).ToNativeArray(Allocator.Temp);
                    foreach (var member in members) _service.TryKeepDepartingRental(member.m_Citizen, departure);
                }
            }
            catch (Exception error) { Mod.Log.Error(error, "Could not secure a departing renter's bicycle."); }
        }
    }
}

public partial class BikeshareProbeSystem
{
    internal void TryKeepDepartingRental(Entity citizen, Entity household)
    {
        if (!_rentalByCitizen.TryGetValue(citizen, out var lease) || lease.Citizen != citizen ||
            !EntityManager.HasComponent<Citizen>(citizen) || !Live(lease.Bike)) return;
        var removing = EntityManager.HasComponent<Deleted>(citizen) ||
            household != Entity.Null && EntityManager.HasComponent<Deleted>(household) &&
            EntityManager.HasComponent<HouseholdMember>(citizen) &&
            EntityManager.GetComponentData<HouseholdMember>(citizen).m_Household == household;
        var bike = lease.Bike;
        if (lease.Custodian != Entity.Null || lease.Operation.Length != 0 ||
            !EntityManager.HasComponent<PersonalCar>(bike) || !EntityManager.HasBuffer<Passenger>(bike)) return;
        var car = EntityManager.GetComponentData<PersonalCar>(bike);
        var active = IsActiveRide(lease);
        var paired = car.m_Keeper == citizen && BorrowerOwns(lease);
        int count = EntityManager.GetBuffer<Passenger>(bike, true).Length;
        if (InterruptedRentalPolicy.CanDetach(removing, active, count == 0, paired,
            EntityManager.HasComponent<ParkedCar>(bike) && ValidReturnParking(EntityManager.GetComponentData<ParkedCar>(bike).m_Lane),
            EntityManager.HasComponent<FixParkingLocation>(bike), StillAboard(lease)))
        {
            // Removal can fall between parking correction and the service's
            // next observation. Close that check before marking the loan idle.
            if (lease.ParkingCheck != InterruptedParking.None)
                RecordParkingOutcome(lease, valid: true, departing: true);
            FinalizeOrphan(lease, _simulation.frameIndex, removing: true);
            return;
        }
        if (count != 1) return;
        var rider = EntityManager.GetBuffer<Passenger>(bike, true)[0].m_Passenger;
        var sameTransport = EntityManager.HasComponent<CurrentTransport>(citizen) &&
            EntityManager.GetComponentData<CurrentTransport>(citizen).m_CurrentTransport == rider;
        var matches = EntityManager.HasComponent<Creature>(rider) &&
            EntityManager.HasComponent<Game.Creatures.Resident>(rider) &&
            EntityManager.GetComponentData<Game.Creatures.Resident>(rider).m_Citizen == citizen &&
            EntityManager.HasComponent<CurrentVehicle>(rider) &&
            EntityManager.GetComponentData<CurrentVehicle>(rider).m_Vehicle == bike;
        if (!InterruptedRentalPolicy.CanProtectRiddenBike(removing, active, paired, count, sameTransport,
            matches, TryDepartureLocation(bike, car, out _))) return;

        // Removal deletes the enabled personal bicycle along with the citizen.
        // Change only its keeper. Leave the rider and passenger buffer to the
        // game. The rental stays charged and unavailable until legal parking.
        lease.Actor = rider;
        AttachCustodian(lease);
        EntityManager.SetComponentEnabled<BicycleOwner>(citizen, false);
        ServiceEvent("rental_departure_protected", null, lease,
            (car.m_State & PersonalCarFlags.Boarding) != 0
                ? EntityManager.HasComponent<Unspawned>(bike)
                    ? "Native rider removal during boarding inside a garage. Bicycle remains on loan."
                    : "Native rider removal during boarding. Bicycle remains on loan."
                : "Native rider removal pending. Bicycle remains on loan.");
    }

    private bool TryDepartureLocation(Entity bike, PersonalCar car, out Entity lane)
    {
        lane = Entity.Null;
        var state = car.m_State & ~PersonalCarFlags.HomeTarget;
        // The household can disappear on the first frame with a passenger,
        // before PersonalCarAI changes Boarding to Transporting.
        if (state != PersonalCarFlags.Boarding && state != PersonalCarFlags.Transporting &&
            state != PersonalCarFlags.Disembarking ||
            !EntityManager.HasComponent<Bicycle>(bike) || !EntityManager.HasComponent<Moving>(bike) ||
            !EntityManager.HasComponent<CarCurrentLane>(bike) || !EntityManager.HasComponent<Transform>(bike) ||
            EntityManager.HasComponent<Game.Tools.Temp>(bike) ||
            EntityManager.HasComponent<TripSource>(bike) || EntityManager.HasComponent<OutOfControl>(bike) ||
            EntityManager.HasComponent<Destroyed>(bike) || EntityManager.HasBuffer<LayoutElement>(bike) ||
            EntityManager.HasComponent<ParkedCar>(bike) || EntityManager.HasComponent<FixParkingLocation>(bike)) return false;
        var current = EntityManager.GetComponentData<CarCurrentLane>(bike);
        lane = current.m_Lane;
        if (!Live(lane) || current.m_ChangeLane != Entity.Null) return false;
        var position = Position(bike);
        if (!math.all(math.isfinite(position))) return false;
        if (!EntityManager.HasComponent<Unspawned>(bike)) return true;

        // At the first tick of indoor boarding the game has already added
        // a passenger, but the bike is still inside the garage. Never search
        // from an unverified position or an outside connection.
        if (!EntityManager.HasComponent<Game.Net.GarageLane>(lane) || !ValidReturnParking(lane)) return false;
        var connection = EntityManager.GetComponentData<Game.Net.ConnectionLane>(lane);
        var flags = current.m_LaneFlags;
        return InterruptedRentalPolicy.VerifiedIndoorBoarding(state == PersonalCarFlags.Boarding,
            (flags & CarLaneFlags.EndReached) != 0, (flags & CarLaneFlags.ParkingSpace) != 0,
            (flags & CarLaneFlags.Connection) != 0,
            (connection.m_Flags & (Game.Net.ConnectionLaneFlags.Parking | Game.Net.ConnectionLaneFlags.Outside)) ==
                Game.Net.ConnectionLaneFlags.Parking, CloseToGarage(lane, position));
    }

    private bool DepartureMarker(ProviderLease lease) =>
        Live(lease.Custodian) && EntityManager.HasComponent<CityBikesCustodian>(lease.Custodian) &&
        EntityManager.GetComponentData<CityBikesCustodian>(lease.Custodian).Bike == lease.Bike;

    private bool HasDepartureCustody(ProviderLease lease) =>
        DepartureMarker(lease) && EntityManager.HasComponent<BicycleOwner>(lease.Custodian) &&
        !EntityManager.IsComponentEnabled<BicycleOwner>(lease.Custodian) &&
        EntityManager.GetComponentData<BicycleOwner>(lease.Custodian).m_Bicycle == lease.Bike;

    private void TickDepartingRental(ProviderLease lease, uint frame)
    {
        var bike = lease.Bike;
        if (lease.ParkingCheck != InterruptedParking.None || !Live(bike) ||
            !EntityManager.HasComponent<PersonalCar>(bike) || !EntityManager.HasBuffer<Passenger>(bike)) return;
        var car = EntityManager.GetComponentData<PersonalCar>(bike);
        var search = TryDepartureLocation(bike, car, out var lane);
        if (!InterruptedRentalPolicy.CanParkAfterRemoval(IsActiveRide(lease), !Live(lease.Citizen), !Live(lease.Actor),
            EntityManager.GetBuffer<Passenger>(bike, true).Length, HasDepartureCustody(lease),
            car.m_Keeper == lease.Custodian, search || IntactReturned(lease))) return;
        if (!search)
        {
            FinalizeOrphan(lease, frame, removing: false);
            return;
        }
        RequestSurfaceParking(bike, car, lane);
        lease.ParkingCheck = InterruptedParking.Search;
        ServiceEvent("rental_parking_requested", null, lease, "Native removal finished. Empty bicycle needs local parking.");
    }
}
