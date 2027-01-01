using System;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using ParkingLane = Game.Net.ParkingLane;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private string[] DockOccupants(Entity lane, System.Collections.Generic.HashSet<Entity>? shared, out int untracked)
    {
        untracked = 0;
        if (!IsDedicatedDock(lane) || !EntityManager.HasBuffer<LaneObject>(lane)) return Array.Empty<string>();
        var vehicles = new System.Collections.Generic.List<string>();
        foreach (var entry in EntityManager.GetBuffer<LaneObject>(lane, true))
        {
            var bike = entry.m_LaneObject;
            if (Live(bike) && EntityManager.HasComponent<ParkedCar>(bike) &&
                EntityManager.GetComponentData<ParkedCar>(bike).m_Lane == lane)
            {
                vehicles.Add(ProbeJournal.Key(bike));
                if (shared == null || !shared.Contains(bike)) untracked++;
            }
        }
        return vehicles.ToArray();
    }

    // Use the game's actual parking occupancy both for pathfinding and visuals.
    // Limit work on a busy frame. A 30-space row fills across two updates.
    private void StockSidewalkDocks(uint frame)
    {
        int budget = 20;
        foreach (var station in _stations.Values)
        {
            if (station.Sidewalk is not { } layout || !station.Ready || station.LegacyQuarantined ||
                station.Pickups.Count != 1 || station.Inventory.Stored <= 0 || station.Pickups[0].Capacity != layout.Count || !IsSidewalk(station.Building)) continue;
            var lane = station.Pickups[0].Lane;
            if (!IsDedicatedDock(lane) || !ValidReturnParking(lane) || !EntityManager.HasComponent<Curve>(lane) ||
                !EntityManager.HasComponent<Transform>(station.Building) ||
                !EntityManager.HasBuffer<LaneObject>(lane) || BikeshareProvider(lane) != station.Building) continue;
            int spaces = OpenSidewalkDocks(layout, station, lane);
            for (int slot = 0; slot < layout.Count; slot++)
            {
                if ((spaces & (1 << slot)) == 0) continue;
                if (!DockStoredVehicle(station, lane, slot, layout.CurvePosition(slot), frame)) break;
                if (--budget == 0) return;
            }
        }
    }

    private int OpenSidewalkDocks(SidewalkLayout layout, ProviderStation station, Entity lane)
    {
        int occupied = 0, counted = 0;
        foreach (var entry in EntityManager.GetBuffer<LaneObject>(lane, true))
        {
            var vehicle = entry.m_LaneObject;
            // A rider might still be manoeuvring. Wait for both parking
            // records to agree rather than pushing a vehicle onto another rack.
            if (!Live(vehicle) || !EntityManager.HasComponent<ParkedCar>(vehicle) ||
                EntityManager.HasComponent<FixParkingLocation>(vehicle)) return 0;
            var parked = EntityManager.GetComponentData<ParkedCar>(vehicle);
            if (parked.m_Lane != lane) return 0;
            var bit = 1 << layout.SlotAt(parked.m_CurvePosition);
            if ((occupied & bit) != 0) return 0;
            occupied |= bit;
            counted++;
        }
        if (counted != SourceOccupancy(lane)) return 0;
        if (EntityManager.HasBuffer<LaneOverlap>(lane))
        {
            foreach (var overlap in EntityManager.GetBuffer<LaneOverlap>(lane, true))
                occupied |= layout.BlockedSlots(overlap.m_ThisStart, overlap.m_ThisEnd);
        }
        return layout.Vacancies(station.Inventory.Stored, occupied);
    }

    private bool DockStoredVehicle(ProviderStation station, Entity lane, int slot, float t, uint frame)
    {
        var vehicle = SharedRentalPrefab(SidewalkLayout.Scooter(slot));
        var lanePrefab = EntityManager.GetComponentData<PrefabRef>(lane).m_Prefab;
        if (!Live(vehicle) || !EntityManager.HasComponent<ObjectGeometryData>(vehicle) ||
            !EntityManager.HasComponent<ParkingLaneData>(lanePrefab)) return false;
        var geometry = EntityManager.GetComponentData<ObjectGeometryData>(vehicle);
        var parking = EntityManager.GetComponentData<ParkingLaneData>(lanePrefab);
        if (math.any(VehicleUtils.GetParkingSize(geometry, out _) > VehicleUtils.GetParkingSize(parking))) return false;
        var transform = VehicleUtils.CalculateParkingSpaceTarget(EntityManager.GetComponentData<ParkingLane>(lane),
            parking, geometry, EntityManager.GetComponentData<Curve>(lane),
            EntityManager.GetComponentData<Transform>(station.Building), t);
        if (!_fleets.TryDockStored(station.Fleet, out var id)) return false;
        var stock = new ProviderLease {
            Id = id, Station = station, Provider = station.Building, PickupLane = lane,
            StartFrame = frame, ReturnFrame = frame, ServiceState = 1
        };
        RegisterProviderLease(stock);
        try
        {
            CreateBicycle(Entity.Null, lane, frame, bike => stock.Bike = bike, slot, t);
            AttachCustodian(stock);
            // FixParkingLocation clears the assigned lane and searches the
            // neighbourhood. The dock already has an exact, verified space.
            EntityManager.SetComponentData(stock.Bike, transform);
            stock.PickupPosition = transform.m_Position;
            EntityManager.RemoveComponent<Unspawned>(stock.Bike);
            if (!EntityManager.HasComponent<Updated>(stock.Bike)) EntityManager.AddComponent<Updated>(stock.Bike);
            // The game's vehicle ReferencesSystem registers each created
            // ParkedCar in LaneObject once. Only update the service indexes.
            _parkingOccupancy[lane] = SourceOccupancy(lane) + 1;
            IndexStationReturn(stock);
        }
        catch (Exception error)
        {
            // A partially constructed entity still owns its credit. Keep it
            // out of circulation and never issue a duplicate from storage.
            if (EntityManager.Exists(stock.Bike)) stock.ServiceState = 5;
            else if (_fleets.Release(station.Fleet, id)) RemoveProviderLease(stock);
            Mod.Log.Warn("Could not stock sidewalk dock " + ProbeJournal.Key(lane) + ": " + error);
            return false;
        }
        ServiceEvent("sidewalk_stock_placed", null, stock, "Stored vehicle assigned to dock " + ProbeJournal.Key(lane));
        return true;
    }
}
