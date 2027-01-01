using System;
using System.Linq;
using System.Collections.Generic;
using Game.Citizens;
using PersonalCar = Game.Vehicles.PersonalCar;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;

namespace Bikeshareprototype;

internal enum RemovalPhase { Idle, Requested, Draining, Clearing, Verifying, Ready, Blocked }

public partial class BikeshareProbeSystem
{
    // Session only. Loading any save, including a backup, never resumes demolition.
    internal RemovalPhase Removal { get; private set; }
    internal int Remaining { get; private set; }
    private uint _lastProgress;
    private uint _nextRemovalReport;
    private EntityQuery _newBuildings;

    private void InitializeRemoval()
    {
        _newBuildings = GetEntityQuery(new EntityQueryDesc {
            Any = new[] { ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Game.Objects.NetObject>() },
            All = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<PrefabRef>() },
            None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Game.Tools.Temp>() }
        });
    }

    private void ResetRemoval()
    {
        Removal = RemovalPhase.Idle;
        Remaining = 0;
    }

    internal void RequestRemoval()
    {
        if (Removal == RemovalPhase.Idle)
            Removal = _faulted ? RemovalPhase.Blocked : RemovalPhase.Requested;
    }

    private void UpdateRemoval(uint frame)
    {
        if (Removal == RemovalPhase.Blocked) return;
        try
        {
            if (Removal == RemovalPhase.Ready)
            {
                // Never silently demolish a station placed after cleanup.
                if (!_newBuildings.IsEmptyIgnoreFilter)
                {
                    var stations = World.GetOrCreateSystemManaged<BikeshareStationPrefabSystem>().RegisteredEntities(true);
                    using var buildings = _newBuildings.ToComponentDataArray<PrefabRef>(Allocator.Temp);
                    foreach (var building in buildings)
                        if (stations.Contains(building.m_Prefab)) { ResetRemoval(); break; }
                }
                return;
            }
            if (Removal == RemovalPhase.Draining) TickReturnedService(frame);
            if ((frame & 63) != 0) return;
            Dependency.Complete();
            EntityManager.CompleteAllTrackedJobs();
            var transport = World.GetOrCreateSystemManaged<DistributionVanSystem>();
            if (Removal == RemovalPhase.Requested)
            {
                PrivateObjects(remove: false); // Check every catalog before changing the city.
                _lastProgress = frame;
                _nextRemovalReport = frame;
                // Stop dispatch immediately. Keep the manifest until disposal is confirmed.
                foreach (var trip in transport.Trips.ToArray())
                {
                    if (Occupied(trip.Van) || Occupied(trip.Trailer))
                        throw new InvalidOperationException("Occupied delivery vehicle.");
                    transport.Remove(trip.Id);
                }
                Removal = RemovalPhase.Draining;
            }
            if (Removal == RemovalPhase.Draining)
            {
                TickProvider(frame);
                int pending = 0;
                foreach (var lease in _providerLeases.Values.ToArray())
                {
                    if (lease.ServiceState != 0 || !EntityManager.Exists(lease.Bike) || NativeBorrower(lease)) continue;
                    pending++;
                    if (!lease.Rented && !lease.Returning && Live(lease.Bike) && EntityManager.HasComponent<ParkedCar>(lease.Bike)
                        && !Occupied(lease.Bike) && Live(lease.Citizen) && EntityManager.HasComponent<PersonalCar>(lease.Bike)
                        && EntityManager.GetComponentData<PersonalCar>(lease.Bike).m_Keeper == lease.Citizen)
                        WithdrawUnusedOffer(lease, LeaseActor(lease), frame, "City Bikes removal");
                }
                if (pending != Remaining) _lastProgress = frame;
                Remaining = pending;
                if (frame >= _nextRemovalReport)
                {
                    Mod.Log.Info($"Removal waiting for {pending} rentals or reservations, {transport.Trips.Count()} deliveries and {_fareRoutes.Count} fare checks.");
                    _nextRemovalReport = frame + 2048;
                }
                if (frame - _lastProgress > Game.Simulation.TimeSystem.kTicksPerDay)
                    throw new InvalidOperationException("No rental or route progress for a game day.");
                if (Remaining != 0 || _fareRoutes.Count != 0 || _retiredFareRouteOwners.Count != 0 ||
                    transport.Trips.Any() || !transport.ReleaseRemovalRoutes()) return;
                _lastProgress = frame;
                // A rider can leave the city while parked bikes are removed in batches.
                // Finish the handoff now so departure handling cannot reclaim their bike.
                FinishNativeHandoffs();
                Removal = RemovalPhase.Clearing;
            }
            if (Removal == RemovalPhase.Clearing)
            {
                int pending = ClearParkedFleet(frame);
                if (pending != Remaining) _lastProgress = frame;
                Remaining = pending;
                if (Remaining == 0)
                {
                    // All trips have finished. Discard the accounts together, without
                    // crediting cargo to another station or changing the treasury.
                    ResetProviderSession(frame);
                    ResetDistribution();
                    _loadedForCleanup = true;
                    _markerSweep.Reset();
                    Remaining = PrivateObjects(remove: true);
                    Removal = RemovalPhase.Verifying;
                }
            }
            else if (Removal == RemovalPhase.Verifying)
            {
                int pending = _custodianMarkers.CalculateEntityCount() + _loadingMarkers.CalculateEntityCount()
                    + _areaMarkers.CalculateEntityCount() + _costMarkers.CalculateEntityCount()
                    + _recoveryMarkers.CalculateEntityCount();
                if (pending == 0) pending = PrivateObjects(remove: false);
                if (pending != Remaining) _lastProgress = frame;
                Remaining = pending;
                if (Remaining == 0)
                {
                    Mod.Log.Info("Removal verified. No City Bikes stations, collectors, custodians or route helpers remain.");
                    Removal = RemovalPhase.Ready;
                    return;
                }
            }
            if (frame - _lastProgress > 8192)
                throw new InvalidOperationException($"No progress in {Removal}, remaining {Remaining}.");
        }
        catch (Exception error)
        {
            Removal = RemovalPhase.Blocked;
            Mod.Log.Warn("City Bikes removal stopped: " + error);
        }
    }

    // A rental already uses a native bicycle and the game's normal two-way
    // ownership. Leave that relationship and the current trip untouched.
    private bool NativeBorrower(ProviderLease lease) =>
        lease.ServiceState == 0 && lease.Rented && !lease.Returning && !lease.StationStock &&
        !Live(lease.Custodian) && !Live(lease.PreviousOwner.m_Bicycle) &&
        Live(lease.Bike) && EntityManager.HasComponent<Bicycle>(lease.Bike) &&
        EntityManager.HasComponent<PersonalCar>(lease.Bike) &&
        EntityManager.GetComponentData<PersonalCar>(lease.Bike).m_Keeper == lease.Citizen &&
        Live(lease.Citizen) && EntityManager.HasComponent<Citizen>(lease.Citizen) &&
        EntityManager.HasComponent<BicycleOwner>(lease.Citizen) &&
        EntityManager.IsComponentEnabled<BicycleOwner>(lease.Citizen) &&
        EntityManager.GetComponentData<BicycleOwner>(lease.Citizen).m_Bicycle == lease.Bike;

    private void FinishNativeHandoffs()
    {
        // Check the reverse links once, before releasing any active rentals.
        var riders = new Dictionary<Entity, Entity>();
        var handoffs = _providerLeases.Values.Where(NativeBorrower).ToArray();
        foreach (var lease in handoffs) riders.Add(lease.Citizen, lease.Bike);
        using var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Bicycle>(),
            ComponentType.ReadOnly<PersonalCar>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
        using var bikes = query.ToEntityArray(Allocator.TempJob);
        using var cars = query.ToComponentDataArray<PersonalCar>(Allocator.TempJob);
        for (int i = 0; i < bikes.Length; i++)
            if (riders.TryGetValue(cars[i].m_Keeper, out var rental) && rental != bikes[i])
                throw new InvalidOperationException("A rental borrower has another bicycle.");
        var names = World.GetOrCreateSystemManaged<Game.UI.NameSystem>();
        foreach (var bike in riders.Values)
            if (names.TryGetCustomName(bike, out var name) && (name == "City Bike" || name == "City Scoot"))
                names.SetCustomName(bike, null!);
        foreach (var lease in handoffs) RemoveProviderLease(lease);
        Mod.Log.Info($"Removal handed off {riders.Count} active rentals, {bikes.Length} native bicycles and scooters present.");
    }

    private int ClearParkedFleet(uint frame)
    {
        int remaining = 0, removed = 0, repairedParking = 0;
        bool report = frame >= _nextRemovalReport;
        if (report) _nextRemovalReport = frame + 2048;
        foreach (var lease in _providerLeases.Values)
        {
            var bike = lease.Bike;
            if (!EntityManager.Exists(bike)) continue;
            remaining++;
            // A lease alone is never authority to remove a citizen's vehicle.
            if (removed >= CleanupBatch || !Live(bike) || lease.ServiceState == 0 ||
                !Live(lease.Custodian) || !EntityManager.HasComponent<CityBikesCustodian>(lease.Custodian) ||
                EntityManager.GetComponentData<CityBikesCustodian>(lease.Custodian).Bike != bike ||
                !EntityManager.HasComponent<Bicycle>(bike) || !EntityManager.HasComponent<ParkedCar>(bike) ||
                !EntityManager.HasBuffer<Passenger>(bike) || Occupied(bike) ||
                !EntityManager.HasComponent<PersonalCar>(bike) ||
                EntityManager.GetComponentData<PersonalCar>(bike).m_Keeper != lease.Custodian ||
                !EntityManager.HasComponent<BicycleOwner>(lease.Custodian) ||
                EntityManager.GetComponentData<BicycleOwner>(lease.Custodian).m_Bicycle != bike)
            {
                if (report && remaining <= 10 && Live(bike))
                {
                    var keeper = EntityManager.HasComponent<PersonalCar>(bike)
                        ? EntityManager.GetComponentData<PersonalCar>(bike).m_Keeper : Entity.Null;
                    Mod.Log.Info($"Removal pending state {lease.ServiceState}, parked {EntityManager.HasComponent<ParkedCar>(bike)}, occupied {Occupied(bike)}, custodian {Live(lease.Custodian)}, keeper matches {keeper == lease.Custodian}, citizen keeper {Live(keeper) && EntityManager.HasComponent<Citizen>(keeper)}.");
                }
                continue;
            }
            // A closed or missing parking lane prevents reuse, not disposal.
            if (!IntactReturned(lease)) repairedParking++;
            var lane = EntityManager.GetComponentData<ParkedCar>(bike).m_Lane;
            if (Live(lane) && !EntityManager.HasComponent<PathfindUpdated>(lane))
                EntityManager.AddComponent<PathfindUpdated>(lane);
            EntityManager.AddComponent<Deleted>(bike);
            removed++;
        }
        if (repairedParking > 0) Mod.Log.Info($"Removal cleared {repairedParking} verified fleet vehicles with unusable parking.");
        return remaining;
    }

    private bool Occupied(Entity entity) => Live(entity) && EntityManager.HasBuffer<Passenger>(entity)
        && EntityManager.GetBuffer<Passenger>(entity, true).Length != 0;

    private int PrivateObjects(bool remove)
    {
        // Match registered prefabs even for disconnected stations and orphaned
        // collectors. Native bikes share their prefab with privately owned bikes.
        var stationSystem = World.GetOrCreateSystemManaged<BikeshareStationPrefabSystem>();
        var stations = stationSystem.RegisteredEntities(true);
        if (stationSystem.RegisteredEntities().Length != CityBikesStationCatalog.Stations.Count ||
            !World.GetOrCreateSystemManaged<VanProbePrefabSystem>().TryGetReadyPrefab(out var van) ||
            !World.GetOrCreateSystemManaged<HeavyCollectorPrefabSystem>().TryGetReady(out var tractor, out var trailer))
            throw new InvalidOperationException("Cannot verify City Bikes prefabs.");
        using var query = EntityManager.CreateEntityQuery(new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<PrefabRef>() },
            Any = new[] { ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Game.Objects.NetObject>(), ComponentType.ReadOnly<Vehicle>(),
                ComponentType.ReadOnly<Car>(), ComponentType.ReadOnly<CarTrailer>(),
                ComponentType.ReadOnly<CityBikesVan>(), ComponentType.ReadOnly<CityBikesTrailer>() },
            None = new[] { ComponentType.ReadOnly<Game.Tools.Temp>() },
            Options = EntityQueryOptions.IncludeDisabledEntities
        });
        using var objects = query.ToEntityArray(Allocator.TempJob);
        using var refs = query.ToComponentDataArray<PrefabRef>(Allocator.TempJob);
        int count = 0;
        for (int i = 0; i < objects.Length; i++)
        {
            var prefab = refs[i].m_Prefab;
            var entity = objects[i];
            if (prefab != van && prefab != tractor && prefab != trailer && !stations.Contains(prefab)) continue;
            count++;
            if (!remove || !Live(entity) || Occupied(entity))
                continue;
            EntityManager.AddComponent<Deleted>(entity);
        }
        return count;
    }
}

public partial class DistributionVanSystem
{
    internal bool ReleaseRemovalRoutes()
    {
        foreach (var estimate in _roadEstimates.Values)
            if (Live(estimate.Request) && EntityManager.HasComponent<PathOwner>(estimate.Request) &&
                (EntityManager.GetComponentData<PathOwner>(estimate.Request).m_State & PathFlags.Pending) != 0)
                return false;
        ResetCollectionCosts();
        return true;
    }
}
