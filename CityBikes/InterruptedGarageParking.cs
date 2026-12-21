using System;
using Game.Citizens;
using Game.Common;
using Game.Net;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using PersonalCar = Game.Vehicles.PersonalCar;
using Transform = Game.Objects.Transform;
using Unspawned = Game.Objects.Unspawned;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private EntityQuery _parkingParameters;
    private const string LocalParkingOperation = "local-parking";

    private float ParkingRadius()
    {
        const float defaultMetres = 150f;
        if (!_parkingParameters.TryGetSingleton<Game.Prefabs.ParkingParametersData>(out var parameters))
            return defaultMetres;
        var distance = parameters.m_MaxParkingSearchDistance;
        return math.isfinite(distance) && distance > 0f ? math.min(distance, defaultMetres) : defaultMetres;
    }

    private bool CloseToGarage(Entity lane, float3 position)
    {
        if (!EntityManager.HasComponent<Curve>(lane)) return false;
        var entrance = VehicleUtils.CalculateTransform(EntityManager.GetComponentData<Curve>(lane), 0.5f).m_Position;
        var radius = ParkingRadius();
        return math.distancesq(entrance, position) <= radius * radius;
    }

    // The game's parking repair searches surface lanes. It clears the keeper and
    // leaves the same unspawned vehicle with a null lane if no rack fits. Only
    // this observed outcome qualifies for a single nearby station attempt.
    private bool TryNearbyGarage(ProviderLease lease, Entity currentLane, Entity keeper)
    {
        var bike = lease.Bike;
        if (currentLane != Entity.Null || !Live(keeper) ||
            StillAboard(lease) || !EntityManager.HasComponent<Unspawned>(bike) ||
            !EntityManager.HasComponent<Transform>(bike) || !EntityManager.HasComponent<PersonalCar>(bike) ||
            !EntityManager.HasBuffer<Passenger>(bike) || EntityManager.GetBuffer<Passenger>(bike, true).Length != 0)
            return false;
        var car = EntityManager.GetComponentData<PersonalCar>(bike);
        if (car.m_Keeper != Entity.Null || (car.m_State & ~PersonalCarFlags.HomeTarget) != 0) return false;
        var position = Position(bike);
        if (!math.all(math.isfinite(position))) return false;
        var radius = InterruptedRentalPolicy.GarageSearchRadius(ParkingRadius(), _journal.Configuration.pickupRadius);
        var nearest = radius * radius;
        ProviderStation? receiver = null;
        Entity lane = Entity.Null;
        int holds = 0;
        foreach (var station in _stations.Values)
        {
            if (!station.Ready || station.LegacyQuarantined) continue;
            foreach (var pick in station.Pickups)
            {
                if (!pick.Garage || !(math.distancesq(pick.Position, position) <= nearest) ||
                    !ValidReturnParking(pick.Lane) || !EntityManager.HasComponent<GarageLane>(pick.Lane) ||
                    !EntityManager.HasComponent<Curve>(pick.Lane) || BikeshareProvider(pick.Lane) != station.Building ||
                    !IndoorReturnReady(station)) continue;
                var connection = EntityManager.GetComponentData<ConnectionLane>(pick.Lane);
                if ((connection.m_Flags & (ConnectionLaneFlags.Parking | ConnectionLaneFlags.Outside)) !=
                    ConnectionLaneFlags.Parking) continue;
                var garage = EntityManager.GetComponentData<GarageLane>(pick.Lane);
                if (SourceOccupancy(pick.Lane) >= garage.m_VehicleCapacity) continue;
                var entrance = VehicleUtils.CalculateTransform(EntityManager.GetComponentData<Curve>(pick.Lane), 0.5f);
                var distance = math.distancesq(position, entrance.m_Position);
                if (!(distance <= nearest)) continue;
                var parking = StationParking(station.Building);
                var inventory = station.Inventory;
                var required = InterruptedRentalPolicy.HoldsRequired(
                    math.min(parking.IndoorCapacity, inventory.Capacity), parking.IndoorParked,
                    inventory.Stored, inventory.Inbound, inventory.DockOffers);
                if (required < 0) continue;
                receiver = station;
                lane = pick.Lane;
                nearest = distance;
                holds = required;
            }
        }
        if (receiver == null || !SetAsideLocalStock(receiver, holds)) return false;

        // Preserve the loan, the native entity and the original fare. The game
        // resolves this real garage lane. No citizen or station-to-station trip
        // is moved, and no credit is awarded for parking an active rental.
        lease.ParkingCheck = InterruptedParking.Garage;
        car.m_Keeper = keeper;
        EntityManager.SetComponentData(bike, car);
        EntityManager.SetComponentData(bike, new ParkedCar(lane, 0.5f));
        EntityManager.SetComponentData(bike, VehicleUtils.CalculateTransform(EntityManager.GetComponentData<Curve>(lane), 0.5f));
        // FixParkingLocationSystem only processes vehicles with both components.
        // The native surface attempt consumed the first Updated tag.
        EntityManager.AddComponentData(bike, new FixParkingLocation(Entity.Null, bike));
        if (!EntityManager.HasComponent<Updated>(bike)) EntityManager.AddComponent<Updated>(bike);
        if (!EntityManager.HasComponent<PathfindUpdated>(lane)) EntityManager.AddComponent<PathfindUpdated>(lane);
        _parkingOccupancy[lane] = SourceOccupancy(lane) + 1;
        ServiceEvent("rental_garage_requested", null, lease, "Surface parking failed. Requested a free local bicycle garage space.");
        return true;
    }

    // Stored credits do not have vehicle entities. A real parked bicycle has
    // priority over issuing one of those credits. Hold it in the same account,
    // with no collector or cargo, until a physical and a ledger slot both open.
    private static bool IsLocalParkingHold(ProviderLease lease) =>
        lease.StationStock && lease.ServiceState == 6 && lease.Operation == LocalParkingOperation;

    private bool SetAsideLocalStock(ProviderStation station, int required)
    {
        if (required == 0) return true;
        if (required < 0 || required > station.Inventory.Stored) return false;
        for (int i = 0; i < required; i++)
        {
            if (!_fleets.TryReserveStoredForCollection(station.Fleet, Guid.NewGuid().ToString("N"), out var id))
                return false;
            var hold = new ProviderLease
            {
                Id = id, Station = station, Provider = station.Building, StationStock = true,
                Operation = LocalParkingOperation, ServiceState = 6
            };
            RegisterProviderLease(hold);
            ServiceEvent("parking_stock_held", null, hold, "One existing stored credit set aside at its own station.");
        }
        // Parking holds have no transfer receipt. Record them before a
        // same-frame rental observation can report the new stock count.
        WriteProviderLedger(station, _simulation.frameIndex, "provider_ledger_checkpoint");
        return true;
    }

    private void TickLocalParkingHold(ProviderLease hold)
    {
        var station = hold.Station;
        if (hold.Bike != Entity.Null || hold.Citizen != Entity.Null || hold.NativeRecoveryPickup ||
            station.Inventory.State(hold.Id) != 4) return;
        // On demolition put the credit back on its original inactive account.
        // It must never materialize at another station as a missing rental.
        if (Live(station.Building) && (!IndoorReturnReady(station) || IndoorReturnSlots(station) <= 0)) return;
        if (!_fleets.Release(station.Fleet, hold.Id)) return;
        RemoveProviderLease(hold);
        WriteProviderLedger(station, _simulation.frameIndex, "provider_ledger_checkpoint");
        ServiceEvent("parking_stock_released", null, hold, "Set-aside credit released once to its original station.");
    }
}
