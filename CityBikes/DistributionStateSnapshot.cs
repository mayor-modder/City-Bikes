using System;
using System.IO;
using System.Linq;
using Game.Citizens;
using Game.Prefabs;
using Game.Pathfind;
using Game.Objects;
using Unity.Mathematics;
using Unity.Collections;
using Game.Common;
using Game.Creatures;
using Game.Vehicles;
using Unity.Entities;
using UnityEngine;
using Newtonsoft.Json;
using Transform = Game.Objects.Transform;
using PersonalCar = Game.Vehicles.PersonalCar;

namespace Bikeshareprototype;

[Serializable]
internal sealed class ServiceStateSnapshot
{
    public string session="", time="";
    public uint frame;
    public string returnScan = "";
    public int withdrawnOffers, missingRentals, missingRentalsDetected, missingRentalsWaiting, missingOffers, otherRecoveries;
    public int localParkingHolds;
    public long pendingPathUpdateDeferrals, busyPickupChecks;
    public double providerMeanMs,providerMaxMs,returnMeanMs,returnMaxMs,returnAverageFullChecks,returnAverageLeases;
    public int returnSamples,returnFullChecks;
    public int providerOfferAttempts;
    public bool providerOfferBudgetLimited;
    public double providerOfferMilliseconds;
    public int providerSamples,providerCandidates,providerReturnedChecks,providerPickupChecks,providerPedestrians,providerParked;
    public bool lending, truncated;
    public long custodiansExamined, custodiansReclaimed, custodiansDeferred;
    public long loadingReclaimed, recoveryReclaimed, areaReclaimed, estimateReclaimed, markerDeferred;
    public int orphanCollectionAreas, orphanRouteEstimates;
    public int markerChecksLeft, restoringLosses;
    public int fleet, stored, offered, rented, returned, held, cargo, cleanup, custodians, orphanCustodians, orphanVans, orphanRecoveryPoints, orphanLoadingPoints, uncontrolledVans;
    public ServiceStationSnapshot[] stations=Array.Empty<ServiceStationSnapshot>();
    public ServiceAssetSnapshot[] assets=Array.Empty<ServiceAssetSnapshot>();
    public ServiceVehicleSnapshot[] vehicles=Array.Empty<ServiceVehicleSnapshot>();
    public ServiceTourSnapshot[] tours=Array.Empty<ServiceTourSnapshot>();
    public ServiceTripSnapshot[] trips=Array.Empty<ServiceTripSnapshot>();
}
[Serializable]
internal sealed class ServiceStationSnapshot
{
    public string account="", building="", prefab="";
    public string dockLane="";
    public string[] dockVehicles=Array.Empty<string>();
    public int untrackedDockVehicles;
    public int capacity, fleet, stored, offered, dockOffers, rented, returned, held, cargo, cleanup, inbound;
    public int availableHere;
    public bool ready, road, legacy,hasGarage;
    public int nativeCapacity,nativeParked,indoorCapacity,indoorParked,publicCapacity,publicParked,protectedGarages;
    public string loadingAccess="";
    public float x,y,z,accessDistance,roadWidth,loadingWalk;
}
[Serializable]
internal sealed class ServiceAssetSnapshot
{
    public string asset="",loan="",account="",operation="",bike="",citizen="",custodian="",keeper="",home="",building="",purpose="",reusedFrom="",previousCitizen="";
    public string parkingLane="",prefab="",rentalName="",renter="",homeStation="",rentalStatus="";
    public int state, inventoryState, passengers=-1;
    public bool rackParking,exists,deleted,parked,ownerPaired,custodianMarker,stationStock,homeward,nativeRecovery,recoveryKnown,recoveryMarker;
    public float x,y,z,recoveryX,recoveryY,recoveryZ;
}
[Serializable]
internal sealed class ServiceVehicleSnapshot
{
    public string entity="",lane="",flags="",path="",owner="",components="",prefabComponents="",managedComponents="";
    public int passengers=-1,probeToken;
    public bool owned,unspawned,tripSource;
    public int navigation,pathElements;
    public float x,y,z,speed,maximumSpeed;
}
[Serializable]
internal sealed class ServiceTourSnapshot
{
    public string id="",source="",destination="",recovery="",reason="";
    public string[] loans=Array.Empty<string>();
    public int state,index,retries,capacity,cargo;
    public bool heavy;
    public bool recoveryKnown;
    public uint blockedFrames;
    public int recoveryFailures;
    public bool recoverySuspended;
    public float recoveryX,recoveryY,recoveryZ;
}
[Serializable]
internal sealed class ServiceTripSnapshot
{
    public string id="",van="",trailer="",target="",endpoint="",error="";
    public bool heavy;
    public int state;
    public float distance,x,y,z;
    public bool pathEnd,progressKnown;
    public uint progressFrame;
}
public partial class BikeshareProbeSystem
{
    private void WriteServiceState(string filename)
    {
        if (!CityBikesDiagnostics.Enabled) return;
        try
        {
            var inventories=_stations.Values.Select(s=>s.Inventory).ToArray();
            var sharedBikes = _hasSidewalkDocks
                ? new System.Collections.Generic.HashSet<Entity>(_providerLeases.Values.Select(l => l.Bike))
                : null;
            var state=new ServiceStateSnapshot
            {
                returnScan="optimized",
                withdrawnOffers=_withdrawnOffers,missingRentals=_missingRentals,
                missingRentalsDetected=_missingRentalsDetected,
                missingRentalsWaiting=_providerLeases.Values.Count(l => l.ServiceState == 6 && l.RecoveryKind == "activeRental"),
                localParkingHolds=_providerLeases.Values.Count(IsLocalParkingHold),
                missingOffers=_missingOffers,otherRecoveries=_otherRecoveries,
                session=_distributionSession,frame=_simulation.frameIndex,
                pendingPathUpdateDeferrals=World.GetOrCreateSystemManaged<DistributionVanSystem>().DeferredPendingUpdates,
                busyPickupChecks=World.GetOrCreateSystemManaged<DistributionVanSystem>().BusyPickupChecks,
                time=World.GetOrCreateSystemManaged<Game.Simulation.TimeSystem>().GetCurrentDateTime().ToString("yyyy-MM-dd HH:mm:ss"),
                lending=_journal.Configuration.providerEnabled,truncated=_providerLeases.Count>512,
                returnMeanMs=_returnScanSamples>0?_returnScanTicks*1000.0/System.Diagnostics.Stopwatch.Frequency/_returnScanSamples:0,
                returnMaxMs=_returnScanMaxMs,returnSamples=_returnScanSamples,returnFullChecks=_returnFullChecks,
                returnAverageFullChecks=_returnScanSamples>0?(double)_returnFullChecksTotal/_returnScanSamples:0,
                returnAverageLeases=_returnScanSamples>0?(double)_returnLeasesTotal/_returnScanSamples:0,
                providerMeanMs=_providerScanSamples>0?_providerScanTicks*1000.0/System.Diagnostics.Stopwatch.Frequency/_providerScanSamples:0,
                providerOfferAttempts=_offerBudget.Attempts,providerOfferBudgetLimited=_providerOfferBudgetLimited,providerOfferMilliseconds=_providerOfferMilliseconds,
                providerMaxMs=_providerScanMaxMs,providerSamples=_providerScanSamples,providerCandidates=_offerWork.Actors,
                providerReturnedChecks=_offerWork.Returned,providerPickupChecks=_offerWork.Pickups,providerPedestrians=_providerActorCount,providerParked=_providerParkedCount,
                fleet=inventories.Sum(i=>i.FleetSize),stored=inventories.Sum(i=>i.Stored),offered=inventories.Sum(i=>i.Offered),
                rented=inventories.Sum(i=>i.Rented),returned=inventories.Sum(i=>i.Idle),held=inventories.Sum(i=>i.Held),
                cargo=inventories.Sum(i=>i.Cargo),cleanup=inventories.Sum(i=>i.CleanupPending),
                stations=_stations.Values.Select(s=>
                {
                    var access = World.GetOrCreateSystemManaged<DistributionVanSystem>().StationRoadAccess(s.Building,out var accessDistance,out var roadWidth,out var walk);
                    var laneCount=0;var nativeCapacity=0;var nativeParked=0;var fee=0;
                    if(Live(s.Building))VehicleUtils.GetParkingData(this,s.Building,ref laneCount,ref nativeCapacity,ref nativeParked,ref fee);
                    var parking=StationParking(s.Building);
                    var dock=s.Sidewalk!=null && s.Pickups.Count==1 ? s.Pickups[0].Lane : Entity.Null;
                    var parkedAtDock = DockOccupants(dock, sharedBikes, out int untracked);
                    var position=Live(s.Building)&&EntityManager.HasComponent<Transform>(s.Building)?Position(s.Building):default;
                    return new ServiceStationSnapshot
                    {
                    dockLane=ProbeJournal.Key(dock),dockVehicles=parkedAtDock,untrackedDockVehicles=untracked,
                    indoorCapacity=parking.IndoorCapacity,indoorParked=parking.IndoorParked,publicCapacity=parking.PublicCapacity,publicParked=parking.PublicParked,
                    protectedGarages=s.Pickups.Count(p=>p.Garage&&_garageProtected.Contains(p.Lane)),
                    hasGarage=s.Pickups.Any(p=>p.Garage),nativeCapacity=nativeCapacity,nativeParked=nativeParked,
                    x=position.x,y=position.y,z=position.z,accessDistance=accessDistance,roadWidth=roadWidth,loadingAccess=access,loadingWalk=walk,
                    account=s.Fleet.Epoch,building=ProbeJournal.Key(s.Building),prefab=s.Prefab,capacity=s.Inventory.Capacity,
                    fleet=s.Inventory.FleetSize,stored=s.Inventory.Stored,offered=s.Inventory.Offered,dockOffers=s.Inventory.DockOffers,rented=s.Inventory.Rented,
                    returned=s.Inventory.Idle,held=s.Inventory.Held,cargo=s.Inventory.Cargo,cleanup=s.Inventory.CleanupPending,
                    inbound=s.Inventory.Inbound,ready=s.Ready,road=Accessible(s),legacy=s.LegacyQuarantined
                    ,availableHere=AvailableAt(s)
                    };
                }).ToArray(),
                assets=_providerLeases.Values.Take(512).Select(AssetSnapshot).ToArray(),
                vehicles=ServiceVehicles(),
                tours=_tours.Values.Select(t=>new ServiceTourSnapshot {id=t.Id,source=t.SourceEpoch,destination=t.DestinationEpoch,
                    recovery=ProbeJournal.Key(t.Recovery),reason=t.Reason,cargo=Cargo(t).Count,loans=t.Assets.ToArray(),state=t.State,index=t.Index,retries=t.Retries,capacity=t.Capacity,heavy=t.Heavy,
                    blockedFrames=t.Progress.Age(_simulation.frameIndex),recoveryFailures=t.Progress.failures,recoverySuspended=t.Progress.Suspended,
                    recoveryKnown=t.RecoveryPositionKnown,recoveryX=t.RecoveryPosition.x,recoveryY=t.RecoveryPosition.y,recoveryZ=t.RecoveryPosition.z}).ToArray(),
                trips=World.GetOrCreateSystemManaged<DistributionVanSystem>().Trips.Select(t=>
                {
                    if (!TryServicePosition(t.Van, out var p)) p = t.LastPosition;
                    return new ServiceTripSnapshot {id=t.Id,van=ProbeJournal.Key(t.Van),trailer=ProbeJournal.Key(t.Trailer),heavy=t.Heavy,target=ProbeJournal.Key(t.Target),
                        endpoint=ProbeJournal.Key(t.EndpointLane),error=t.Error,state=t.State,distance=t.Distance,x=p.x,y=p.y,z=p.z,
                        progressKnown=t.Progress.Known,progressFrame=t.Progress.Frame,
                        pathEnd=Live(t.Van)&&EntityManager.HasComponent<CarCurrentLane>(t.Van)&&VehicleUtils.PathEndReached(EntityManager.GetComponentData<CarCurrentLane>(t.Van))};
                }).ToArray()
            };
            state.custodians = _custodianMarkers.CalculateEntityCount();
            var leaseKeepers = new System.Collections.Generic.HashSet<Entity>(_providerLeases.Values.Select(l => l.Custodian));
            state.orphanCustodians = state.custodians - leaseKeepers.Count(k => Live(k) && _custodianMarkers.Matches(k));
            state.custodiansExamined = _keepersExamined;
            state.custodiansReclaimed = _keepersReclaimed;
            state.custodiansDeferred = _keepersDeferred;
            ProtectStopMarkers();
            state.orphanRecoveryPoints = UnclaimedMarkers(_recoveryMarkers);
            state.orphanLoadingPoints = UnclaimedMarkers(_loadingMarkers);
            state.orphanCollectionAreas = UnclaimedMarkers(_areaMarkers);
            state.orphanRouteEstimates = UnclaimedMarkers(_costMarkers);
            state.areaReclaimed = _areaReclaimed;
            state.estimateReclaimed = _costReclaimed;
            state.loadingReclaimed = _loadingReclaimed;
            state.recoveryReclaimed = _recoveryReclaimed;
            state.markerDeferred = _markerDeferred;
            state.markerChecksLeft = _markerSweep.Remaining;
            state.restoringLosses = _returnSchedule.RestoringCount;
            var vans=new System.Collections.Generic.HashSet<string>(state.trips.Select(t=>t.van));
            state.orphanVans=state.vehicles.Count(v=>v.owned&&!vans.Contains(v.entity));
            var probeVan=ProbeJournal.Key(World.GetOrCreateSystemManaged<VanProbeSystem>().Van);
            state.uncontrolledVans=state.vehicles.Count(v=>!v.owned&&v.entity!=probeVan);
            File.WriteAllText(Path.Combine(_journal.DirectoryPath,filename),JsonConvert.SerializeObject(state,Formatting.Indented));
        }
        catch(Exception error){Mod.Log.Warn("City Bikes state snapshot unavailable: "+error.Message);}
    }
    private static bool IsCollectorPrefab(string name) => name==VanProbePrefabSystem.PrefabName||name==HeavyCollectorPrefabSystem.TractorName;
    private ServiceVehicleSnapshot[] ServiceVehicles()
    {
        using var query=EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Car>(),ComponentType.ReadOnly<PrefabRef>(),ComponentType.ReadOnly<Transform>(),ComponentType.Exclude<Game.Tools.Temp>());
        using var entities=query.ToEntityArray(Allocator.Temp);
        var collectors = new System.Collections.Generic.Dictionary<Entity, PrefabBase?>();
        var result=new System.Collections.Generic.List<ServiceVehicleSnapshot>();
        foreach(var entity in entities)
        {
            if (!Live(entity)) continue;
            var reference = EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab;
            if (!collectors.TryGetValue(reference, out var prefab))
            {
                prefab = TryResolveProviderPrefab(entity, out var candidate) && IsCollectorPrefab(candidate.name) ? candidate : null;
                collectors[reference] = prefab;
            }
            if (prefab == null) continue;
            var p=Position(entity);
            var row=new ServiceVehicleSnapshot {entity=ProbeJournal.Key(entity),owned=EntityManager.HasComponent<CityBikesVan>(entity),
                x=p.x,y=p.y,z=p.z,unspawned=EntityManager.HasComponent<Unspawned>(entity),tripSource=EntityManager.HasComponent<TripSource>(entity)};
            if(EntityManager.HasComponent<Owner>(entity))row.owner=ProbeJournal.Key(EntityManager.GetComponentData<Owner>(entity).m_Owner);
            if(EntityManager.HasBuffer<Passenger>(entity))row.passengers=EntityManager.GetBuffer<Passenger>(entity).Length;
            if(EntityManager.HasComponent<VanProbeVehicle>(entity))row.probeToken=EntityManager.GetComponentData<VanProbeVehicle>(entity).SessionToken;
            if(!row.owned)
            {
                var names=new System.Collections.Generic.List<string>();
                using(var types=EntityManager.GetComponentTypes(entity,Allocator.Temp))foreach(var type in types)names.Add(type.GetManagedType().FullName);
                row.components=string.Join(",",names);names.Clear();
                var prefabEntity=EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab;
                using(var types=EntityManager.GetComponentTypes(prefabEntity,Allocator.Temp))foreach(var type in types)names.Add(type.GetManagedType().FullName);
                row.prefabComponents=string.Join(",",names);
                row.managedComponents=string.Join(",",prefab.components.Select(c=>c.GetType().FullName));
            }
            if(EntityManager.HasComponent<CarCurrentLane>(entity)) {var lane=EntityManager.GetComponentData<CarCurrentLane>(entity);row.lane=ProbeJournal.Key(lane.m_Lane);row.flags=lane.m_LaneFlags.ToString();}
            if(EntityManager.HasComponent<PathOwner>(entity))row.path=EntityManager.GetComponentData<PathOwner>(entity).m_State.ToString();
            if(EntityManager.HasComponent<Game.Objects.Moving>(entity))row.speed=math.length(EntityManager.GetComponentData<Game.Objects.Moving>(entity).m_Velocity);
            if(EntityManager.HasComponent<CarNavigation>(entity))row.maximumSpeed=EntityManager.GetComponentData<CarNavigation>(entity).m_MaxSpeed;
            if(EntityManager.HasBuffer<CarNavigationLane>(entity))row.navigation=EntityManager.GetBuffer<CarNavigationLane>(entity).Length;
            if(EntityManager.HasBuffer<PathElement>(entity))row.pathElements=EntityManager.GetBuffer<PathElement>(entity).Length;
            result.Add(row); if(result.Count>=128)break;
        }
        return result.ToArray();
    }
    private ServiceAssetSnapshot AssetSnapshot(ProviderLease lease)
    {
        var row=new ServiceAssetSnapshot
        {
            asset=lease.AssetId,loan=lease.Id,account=lease.Station.Fleet.Epoch,operation=lease.Operation,
            reusedFrom=lease.ReusedFrom,previousCitizen=lease.PreviousCitizen,
            bike=ProbeJournal.Key(lease.Bike),citizen=ProbeJournal.Key(lease.Citizen),custodian=ProbeJournal.Key(lease.Custodian),
            nativeRecovery=lease.NativeRecoveryPickup,recoveryKnown=lease.LastBikePositionKnown,
            recoveryMarker=IntactNativeRecovery(lease),recoveryX=lease.LastBikePosition.x,recoveryY=lease.LastBikePosition.y,recoveryZ=lease.LastBikePosition.z,
            state=lease.ServiceState,inventoryState=lease.Station.Inventory.State(lease.Id),stationStock=lease.StationStock,
            home=ProbeJournal.Key(lease.Home),homeward=lease.HomewardObserved,exists=EntityManager.Exists(lease.Bike),
            custodianMarker=Live(lease.Custodian)&&EntityManager.HasComponent<CityBikesCustodian>(lease.Custodian)
        };
        if(Live(lease.Citizen))
        {
            if(EntityManager.HasComponent<CurrentBuilding>(lease.Citizen))row.building=ProbeJournal.Key(EntityManager.GetComponentData<CurrentBuilding>(lease.Citizen).m_CurrentBuilding);
            if(EntityManager.HasComponent<TravelPurpose>(lease.Citizen))row.purpose=EntityManager.GetComponentData<TravelPurpose>(lease.Citizen).m_Purpose.ToString();
        }
        if(!row.exists)return row;
        if(TryResolveProviderPrefab(lease.Bike,out var prefab))row.prefab=prefab.name;
        var names=World.GetOrCreateSystemManaged<Game.UI.NameSystem>();
        names.TryGetCustomName(lease.Bike,out row.rentalName);
        if(SharedRentalDetails(lease,out var renter,out var station,out var status))
        {row.renter=ProbeJournal.Key(renter);row.homeStation=ProbeJournal.Key(station);row.rentalStatus=status;}
        row.deleted=EntityManager.HasComponent<Deleted>(lease.Bike);row.parked=EntityManager.HasComponent<ParkedCar>(lease.Bike);
        if(row.parked){var lane=EntityManager.GetComponentData<ParkedCar>(lease.Bike).m_Lane;row.parkingLane=ProbeJournal.Key(lane);row.rackParking=ValidReturnParking(lane);}
        if(EntityManager.HasBuffer<Passenger>(lease.Bike))row.passengers=EntityManager.GetBuffer<Passenger>(lease.Bike).Length;
        if(EntityManager.HasComponent<PersonalCar>(lease.Bike))
        {
            var keeper=EntityManager.GetComponentData<PersonalCar>(lease.Bike).m_Keeper;row.keeper=ProbeJournal.Key(keeper);
            row.ownerPaired=Live(keeper)&&EntityManager.HasComponent<BicycleOwner>(keeper)&&EntityManager.GetComponentData<BicycleOwner>(keeper).m_Bicycle==lease.Bike;
        }
        if(EntityManager.HasComponent<Transform>(lease.Bike))
        {var p=Position(lease.Bike);row.x=p.x;row.y=p.y;row.z=p.z;}
        return row;
    }
}
