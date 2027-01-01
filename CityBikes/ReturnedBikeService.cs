using System;
using System.Collections.Generic;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Net;
using Game.Pathfind;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using PersonalCar = Game.Vehicles.PersonalCar;
using Transform = Game.Objects.Transform;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private readonly ReturnScanSchedule _returnSchedule = new ReturnScanSchedule();
    private readonly HashSet<ProviderStation> _pendingMissingLedgers = new HashSet<ProviderStation>();
    private readonly Queue<ProviderStation> _missingLedgers = new Queue<ProviderStation>();

    // Each receipt already records the exact credit transfer. Avoid serializing
    // every other loan at both stations for every bike in a restored backlog.
    private void QueueMissingLedger(ProviderStation station)
    {
        if (CityBikesDiagnostics.Enabled && _pendingMissingLedgers.Add(station))
            _missingLedgers.Enqueue(station);
    }
    private void FlushMissingLedgers(uint frame)
    {
        for (int i = 0; i < 2 && _missingLedgers.Count > 0; i++)
        {
            var station = _missingLedgers.Dequeue();
            _pendingMissingLedgers.Remove(station);
            WriteProviderLedger(station, frame, "provider_ledger_checkpoint");
        }
    }
    private long _returnScanTicks,_returnFullChecksTotal,_returnLeasesTotal;
    private int _returnFullChecks;
    private int _returnScanSamples;
    private double _returnScanMaxMs;
    private void TickReturnedService(uint frame)
    {
        if(_providerLeases.Count==0 && _missingLedgers.Count==0)return;
        var started=System.Diagnostics.Stopwatch.GetTimestamp();
        try{TickReturnedServiceCore(frame); FlushMissingLedgers(frame);}
        finally
        {
            var elapsed=System.Diagnostics.Stopwatch.GetTimestamp()-started;
            _returnScanTicks+=elapsed;_returnScanSamples++;_returnFullChecksTotal+=_returnFullChecks;
            _returnScanMaxMs=Math.Max(_returnScanMaxMs,elapsed*1000.0/System.Diagnostics.Stopwatch.Frequency);
        }
    }
    private void RegisterProviderLease(ProviderLease lease, bool restoring = false)
    {
        _providerLeases.Add(lease.Id, lease);
        if (IsLocalParkingHold(lease)) lease.Station.LocalParkingHolds++;
        if (lease.ServiceState == 0 && lease.Citizen != Entity.Null)
            _rentalByCitizen[lease.Citizen] = lease;
        if (!restoring) ScheduleReturnCheck(lease);
    }

    private void ScheduleReturnCheck(ProviderLease lease)
    {
        // A confirmed loss with no dock has no physical arrival or deletion to observe.
        bool waitingForDock = lease.ServiceState == 6 && lease.NativeRecoveryPickup && lease.Operation.Length == 0;
        _returnSchedule.Schedule(lease.Id, lease.ServiceState, waitingForDock || IsLocalParkingHold(lease));
    }

    private void RemoveProviderLease(ProviderLease lease)
    {
        if (_providerLeases.Remove(lease.Id) && IsLocalParkingHold(lease)) lease.Station.LocalParkingHolds--;
        if (_rentalByCitizen.TryGetValue(lease.Citizen, out var indexed) && indexed == lease)
            _rentalByCitizen.Remove(lease.Citizen);
    }

    private void ClearProviderLeases()
    {
        _providerLeases.Clear();
        _rentalByCitizen.Clear();
        _returnSchedule.Clear();
        _pendingMissingLedgers.Clear();
        _missingLedgers.Clear();
    }

    private void TickReturnedServiceCore(uint frame)
    {
        _returnFullChecks=0;
        _pathReturnChecks=0;
        _indoorReturnChecks=0;
        var batch = _returnSchedule.Advance();
        if (batch.Count == 0) return;
        // EntityManager completes the dependencies of each accessed component.
        Dependency.Complete();
        foreach (var token in batch)
        {
            if (!_providerLeases.TryGetValue(token, out var lease)) continue;
            _returnLeasesTotal++;
            CheckLeaseReturn(lease, frame);
            if (_providerLeases.ContainsKey(token))
                ScheduleReturnCheck(lease);
        }
    }

    private void CheckLeaseReturn(ProviderLease lease, uint frame)
    {
        if (IsCustodyProbeHeld(lease)) return;
        if (IsLocalParkingHold(lease)) { TickLocalParkingHold(lease); return; }
        if (TickIndoorStationReturn(lease,frame)) return;
        if (TickPathOnlyReturn(lease, frame)) return;
        if (ReconcileMissingBike(lease)) return;
        // Legacy recovery markers keep their serialized positions. New missing assets
        // recover a fleet credit, so sampling moving bikes is only needed for tracing.
        var trace = CityBikesDiagnostics.Enabled && CityBikesDiagnostics.TraceRentals;
        if (trace) CacheOwnedBikePosition(lease);
        if (!EntityManager.Exists(lease.Bike) && !lease.StationStock &&
            (lease.ServiceState == 1 || lease.ServiceState == 2 || lease.ServiceState == 0 && DistributionPolicy.RequiresPhysicalRecovery(lease.Rented,lease.ReusedFrom.Length>0)))
        { StrandNativeBike(lease, frame); return; }
        if (lease.ServiceState != 0)
        {
            return;
        }
        if (lease.ParkingCheck != InterruptedParking.None) ObserveInterruptedParking(lease);
        if (lease.Rented && lease.Custodian != Entity.Null)
        {
            TickDepartingRental(lease, frame);
            return;
        }
        if (TryReturnOrphan(lease, frame)) return;
        // Uncollected offers already run on the hot return schedule, before resident AI boards.
        if (!lease.Rented && !lease.Returning && Live(lease.Bike) && EntityManager.HasComponent<ParkedCar>(lease.Bike))
        {
            var borrowerActor = LeaseActor(lease);
            if (RequiresGroupTravel(borrowerActor) && !Driving(borrowerActor, lease.Bike))
            {
                WithdrawUnusedOffer(lease, borrowerActor, frame, "Group travel began before the bicycle was collected.");
                return;
            }
        }
        ProtectRackRental(lease);
        if (!lease.Rented || lease.Returning) return;
        var citizenLive = Live(lease.Citizen);
        var goingHome = citizenLive && EntityManager.HasComponent<TravelPurpose>(lease.Citizen) &&
            EntityManager.GetComponentData<TravelPurpose>(lease.Citizen).m_Purpose == Purpose.GoingHome;
        var parked = EntityManager.HasComponent<ParkedCar>(lease.Bike);
        var checkHome = CustodyProbePolicy.NeedsFullHomeCheck(lease.HomewardObserved, goingHome, parked);
        if (citizenLive && (goingHome || checkHome || trace)) RefreshRentalHome(lease);
        if (goingHome)
        {
            lease.HomewardObserved = true;
            PrepareRackHomeRoute(lease);
        }
        if (trace && Live(lease.Bike)) TraceLiveRental(lease, frame);
        if (!checkHome) return;
        // Once protected, a parked bike can wait for its renter to reach home.
        // Check the live building each tick so a brief arrival still transfers custody.
        var atHome = Live(lease.Home) && EntityManager.HasComponent<CurrentBuilding>(lease.Citizen) &&
            EntityManager.GetComponentData<CurrentBuilding>(lease.Citizen).m_CurrentBuilding == lease.Home;
        var guarded = EntityManager.HasComponent<PersonalCar>(lease.Bike) &&
            (EntityManager.GetComponentData<PersonalCar>(lease.Bike).m_State & PersonalCarFlags.HomeTarget) != 0;
        if (!CustodyProbePolicy.NeedsCustodySnapshot(atHome, goingHome, guarded)) return;
        _returnFullChecks++;
        var row = CaptureCustody(lease, frame);
        var lane = row.parked ? EntityManager.GetComponentData<ParkedCar>(lease.Bike).m_Lane : Entity.Null;
        var evidence = new CustodyProbeEvidence
        {
            Enabled = true, Retain = true, Selected = true, Rented = lease.Rented, Returning = lease.Returning,
            BikeLive = row.bikeExists && !row.deleted, Parked = row.parked, ParkingLaneLive = Live(lane), RackParking = ValidReturnParking(lane),
            ParkingCorrection = row.parkingCorrection, PlacementPending = lease.PlacementPending,
            OwnerPaired = row.ownerPaired, AtHome = row.atHome, HomewardObserved = lease.HomewardObserved,
            NativeHomeTarget = row.nativeHomeTarget, ActorInVehicle = row.actorInVehicle,
            PassengerCountKnown = row.passengers >= 0, PassengerCount = row.passengers
        };
        var actor = LeaseActor(lease);
        var targetHome = Live(actor) && EntityManager.HasComponent<Target>(actor) && Live(lease.Home) &&
            Property(EntityManager.GetComponentData<Target>(actor).m_Target) == lease.Home;
        var diverted = Live(actor) && EntityManager.HasComponent<Divert>(actor) &&
            EntityManager.GetComponentData<Divert>(actor).m_Purpose != Purpose.None;
        if (!evidence.NativeHomeTarget && CustodyProbePolicy.CanProtectHomebound(evidence, goingHome, targetHome, diverted))
        {
            var car = EntityManager.GetComponentData<PersonalCar>(lease.Bike);
            car.m_State |= PersonalCarFlags.HomeTarget; EntityManager.SetComponentData(lease.Bike, car);
            evidence.NativeHomeTarget = true;
            ServiceEvent("home_return_guarded", null, lease, "Own empty bike remains parked while its homebound rider finishes walking to the door");
        }
        if (CustodyProbePolicy.BlockReason(evidence).Length == 0) RetainFinishedRental(lease, frame);
    }
    private int NativeRecoveryToken(ProviderLease lease) => Guid.ParseExact(lease.AssetId, "N").GetHashCode();
    private bool IntactNativeRecovery(ProviderLease lease) => lease.NativeRecoveryPickup &&
        !EntityManager.Exists(lease.Bike) && Live(lease.Custodian) &&
        EntityManager.HasComponent<CityBikesRecoveryPoint>(lease.Custodian) &&
        EntityManager.GetComponentData<CityBikesRecoveryPoint>(lease.Custodian).Marker == NativeRecoveryToken(lease) &&
        EntityManager.HasComponent<Transform>(lease.Custodian) && lease.LastBikePositionKnown;
    private void CacheOwnedBikePosition(ProviderLease lease)
    {
        if (lease.StationStock || lease.NativeRecoveryPickup || !Live(lease.Bike) ||
            !EntityManager.HasComponent<PersonalCar>(lease.Bike) || !EntityManager.HasComponent<Transform>(lease.Bike)) return;
        var keeper = lease.ServiceState == 0 ? lease.Citizen : lease.Custodian;
        if (!Live(keeper) || EntityManager.GetComponentData<PersonalCar>(lease.Bike).m_Keeper != keeper ||
            !EntityManager.HasComponent<BicycleOwner>(keeper) || EntityManager.GetComponentData<BicycleOwner>(keeper).m_Bicycle != lease.Bike)
        { lease.LastBikePositionKnown = false; return; }
        var position = Position(lease.Bike);
        if (math.all(math.isfinite(position))) { lease.LastBikePosition = position; lease.LastBikePositionKnown = true; }
    }
    private bool ReconcileMissingBike(ProviderLease lease)
    {
        if (lease.StationStock || EntityManager.Exists(lease.Bike)) return false;
        var inventoryState = lease.Station.Inventory.State(lease.Id);
        if (!DistributionPolicy.CanRestoreMissingCredit(false, false, lease.ServiceState, inventoryState)) return false;
        // Preserve the classification if this credit first has to wait for a dock.
        if (lease.RecoveryKind.Length == 0)
        {
            lease.RecoveryKind = inventoryState == 2 && !lease.Rented ? "withdrawnOffer" :
                inventoryState == 1 && lease.Rented ? "activeRental" : inventoryState == 0 ? "uncollectedOffer" : "other";
            // Report the first confirmed absence, even if a full network defers
            // the distinct inventory transaction past the next save or reload.
            if (lease.RecoveryKind == "activeRental")
            {
                _missingRentalsDetected++;
                if (CityBikesDiagnostics.Enabled)
                    ServiceEvent("rental_missing", null, lease, CityBikesDiagnostics.TraceRentals
                        ? lease.Trace.Describe() : "Assigned vehicle no longer exists before a verified return");
            }
        }
        bool home = Live(lease.Station.Building) && !lease.Station.LegacyQuarantined;
        bool returningOffer = home && lease.Station.Inventory.HoldsOfferDock(lease.Id);
        ProviderStation? destination = returningOffer ? lease.Station :
            lease.Operation.Length == 0 ? IsolatedRefill() : null;
        if (destination == null && home && MayUseFreeDock(lease.Station)) destination = lease.Station;
        if (destination == null)
            foreach (var station in _stations.Values)
                if (station.Ready && !station.LegacyQuarantined && Live(station.Building) && MayUseFreeDock(station))
                { destination=station; break; }
        if(destination==null)
        {
            var newHold = inventoryState != 4;
            var changed=lease.ServiceState!=6||Live(lease.Custodian);
            if(newHold&&!_fleets.MarkRecoveryHeld(lease.Station.Fleet,lease.Id))return false;
            RestoreProviderBorrower(lease);RemoveCustodian(lease);lease.ServiceState=6;lease.Operation="";lease.NativeRecoveryPickup=true;
            if (newHold)
            {
                WriteProviderReceipt(lease, "missing_held");
                QueueMissingLedger(lease.Station);
            }
            if(changed)ServiceEvent("bike_missing_waiting_capacity",null,lease,"Confirmed missing bike credit awaits an empty station dock; no collection trip");
            return true;
        }
        var receipt=new DistributionTour {SourceEpoch=lease.Station.Fleet.Epoch,DestinationEpoch=destination.Fleet.Epoch};
        ServiceEvent("bike_missing_ready",receipt,lease,"Confirmed native deletion; noncargo finite credit will return without a collection trip");
        if (!_fleets.ReconcileMissing(lease.Station.Fleet,lease.Id,destination.Fleet)) return false;
        RestoreProviderBorrower(lease);RemoveCustodian(lease);RemoveProviderLease(lease);
        CountRecovery(lease.RecoveryKind);
        var reason = "Exactly one missing-bike credit returned to an available dock; no physical bike or cargo remains";
        if (CityBikesDiagnostics.Enabled && CityBikesDiagnostics.TraceRentals && lease.RecoveryKind == "activeRental")
            reason += "; " + lease.Trace.Describe();
        ServiceEvent("bike_missing_reconciled",receipt,lease,reason);
        WriteProviderReceipt(lease, "missing", destination);
        QueueMissingLedger(lease.Station);
        if (destination != lease.Station) QueueMissingLedger(destination);
        return true;
    }
    private void StrandNativeBike(ProviderLease lease,uint frame) => ReconcileMissingBike(lease);
    private bool TryReturnOrphan(ProviderLease lease, uint frame)
    {
        if (Live(lease.Citizen) || lease.Returning || !Live(lease.Bike) ||
            !EntityManager.HasComponent<PersonalCar>(lease.Bike)) return false;
        var parked = EntityManager.HasComponent<ParkedCar>(lease.Bike);
        var keeper = EntityManager.GetComponentData<PersonalCar>(lease.Bike).m_Keeper;
        var empty = EntityManager.HasBuffer<Passenger>(lease.Bike) && EntityManager.GetBuffer<Passenger>(lease.Bike, true).Length == 0;
        var actor = LeaseActor(lease);
        if (Live(actor) && EntityManager.HasComponent<CurrentVehicle>(actor)) return false;
        if (!CustodyProbePolicy.CanReconcileMissingBorrower(false, parked,
            parked && ValidReturnParking(EntityManager.GetComponentData<ParkedCar>(lease.Bike).m_Lane),
            EntityManager.HasComponent<FixParkingLocation>(lease.Bike), empty,
            keeper != Entity.Null && keeper != lease.Citizen)) return false;
        return FinalizeOrphan(lease, frame, removing: false);
    }
    private bool FinalizeOrphan(ProviderLease lease, uint frame, bool removing)
    {
        if (!_fleets.MarkIdle(lease.Station.Fleet, lease.Id)) return false;
        lease.ServiceState = 5; AttachCustodian(lease); lease.ServiceState = 1; lease.ReturnFrame = frame;
        // The removal job checks the enabled owner, regardless of the bike's new keeper.
        if (removing) EntityManager.SetComponentEnabled<BicycleOwner>(lease.Citizen, false);
        WriteProviderReceipt(lease, "orphan");
        WriteProviderLedger(lease.Station, frame, "provider_ledger_checkpoint");
        IndexStationReturn(lease);
        ServiceEvent("orphan_returned", null, lease, "Borrower removed, registered bicycle secured empty at legal parking.");
        if(!TickIndoorStationReturn(lease,frame,true))TickPathOnlyReturn(lease,frame,true);
        return true;
    }
    private void RetainFinishedRental(ProviderLease lease, uint frame)
    {
        if (!_fleets.MarkHeld(lease.Station.Fleet, lease.Id)) return;
        // Once held, exceptions leave this asset unavailable, rather than permitting a duplicate refund.
        lease.ServiceState = 5;
        AttachCustodian(lease);
        RestoreProviderBorrower(lease);
        if (!_fleets.MarkIdle(lease.Station.Fleet, lease.Id)) return;
        lease.Returning = false; lease.ServiceState = 1; lease.ReturnFrame = frame;
        IndexStationReturn(lease);
        ServiceEvent("rental_returned", null, lease, "Home completion secured under custodian at valid bicycle parking "+ProbeJournal.Key(EntityManager.GetComponentData<ParkedCar>(lease.Bike).m_Lane));
        ProviderEvent("provider_returned_available", lease, frame, "Completed home journey; same parked bike held for a new rider or a collection van.");
        if(!TickIndoorStationReturn(lease,frame,true))TickPathOnlyReturn(lease,frame,true);
    }
    private void AttachCustodian(ProviderLease lease)
    {
        if (!Live(lease.Custodian)) lease.Custodian = EntityManager.CreateEntity(typeof(CityBikesCustodian), typeof(BicycleOwner));
        EntityManager.SetComponentData(lease.Custodian, new CityBikesCustodian { Bike = lease.Bike });
        EntityManager.SetComponentData(lease.Custodian, new BicycleOwner { m_Bicycle = lease.Bike });
        EntityManager.SetComponentEnabled<BicycleOwner>(lease.Custodian, false);
        var car = EntityManager.GetComponentData<PersonalCar>(lease.Bike);
        car.m_Keeper = lease.Custodian; EntityManager.SetComponentData(lease.Bike, car);
    }
    private void RemoveCustodian(ProviderLease lease)
    {
        if (Live(lease.Custodian))
        {
            if (EntityManager.HasComponent<CityBikesCustodian>(lease.Custodian))
            {
                // End the old native ownership pair as soon as a known handoff completes.
                // The marker survives until the reverse keeper check can cover other vehicles.
                if (EntityManager.GetComponentData<CityBikesCustodian>(lease.Custodian).Bike == lease.Bike &&
                    EntityManager.HasComponent<BicycleOwner>(lease.Custodian) &&
                    !EntityManager.IsComponentEnabled<BicycleOwner>(lease.Custodian) &&
                    EntityManager.GetComponentData<BicycleOwner>(lease.Custodian).m_Bicycle == lease.Bike &&
                    Live(lease.Bike) && EntityManager.HasComponent<PersonalCar>(lease.Bike))
                {
                    var nextKeeper = EntityManager.GetComponentData<PersonalCar>(lease.Bike).m_Keeper;
                    if (nextKeeper != lease.Custodian && Live(nextKeeper))
                        EntityManager.SetComponentData(lease.Custodian, new BicycleOwner());
                }
                // The rolling sweep also covers markers released while the queue is full.
                if (_retiredKeepers.Count < CleanupBatch * 4) _retiredKeepers.Enqueue(lease.Custodian);
            }
            else if (EntityManager.HasComponent<CityBikesRecoveryPoint>(lease.Custodian) &&
                EntityManager.GetComponentData<CityBikesRecoveryPoint>(lease.Custodian).Marker == NativeRecoveryToken(lease))
                EntityManager.DestroyEntity(lease.Custodian);
        }
        lease.Custodian = Entity.Null;
    }
    internal bool IntactReturned(ProviderLease lease)
    {
        if (!Live(lease.Bike) || !Live(lease.Custodian) || !EntityManager.HasComponent<ParkedCar>(lease.Bike) ||
            EntityManager.HasComponent<FixParkingLocation>(lease.Bike) || !EntityManager.HasComponent<PersonalCar>(lease.Bike) ||
            !EntityManager.HasBuffer<Passenger>(lease.Bike) || EntityManager.GetBuffer<Passenger>(lease.Bike, true).Length != 0 ||
            !EntityManager.HasComponent<BicycleOwner>(lease.Custodian)) return false;
        return ValidReturnParking(EntityManager.GetComponentData<ParkedCar>(lease.Bike).m_Lane) &&
            EntityManager.GetComponentData<PersonalCar>(lease.Bike).m_Keeper == lease.Custodian &&
            EntityManager.GetComponentData<BicycleOwner>(lease.Custodian).m_Bicycle == lease.Bike;
    }
    private void RebuildReturnedGrid()
    {
        _returnedGrid.Clear(_journal.Configuration.pickupRadius);
        _stationReturns.Clear();
        foreach(var lease in _providerLeases.Values)
        {
            if(lease.ServiceState!=1||!IntactReturned(lease)||!EntityManager.HasComponent<Transform>(lease.Bike))continue;
            var position=EntityManager.GetComponentData<Transform>(lease.Bike).m_Position;
            _returnedGrid.Add(lease,position.x,position.z);
            IndexStationReturn(lease,EntityManager.GetComponentData<ParkedCar>(lease.Bike).m_Lane);
        }
    }
    private ProviderLease? ClosestReturned(float3 position)
    {
        ProviderLease? best = null;
        var limit = _journal.Configuration.pickupRadius * _journal.Configuration.pickupRadius;
        foreach (var lease in _returnedGrid.Nearby(position.x,position.z))
        {
            if(!_offerWork.TryReturned())break;
            if (lease.ServiceState != 1 || !IntactReturned(lease)) continue;
            var distance = math.distancesq(position, EntityManager.GetComponentData<Transform>(lease.Bike).m_Position);
            if (distance < limit) { limit = distance; best = lease; }
        }
        return best;
    }
    private bool OfferReturned(ProviderLease lease, Entity actor, Entity citizen, Entity home, Entity destination,
        Purpose purpose, BicycleOwner previous, PathOwner path, uint frame, int fare, Entity payer)
    {
        if (lease.ServiceState != 1 || !IntactReturned(lease) ||
            !_fleets.TryReserveIdle(lease.Station.Fleet, lease.Id, ProbeJournal.Key(citizen), out var token)) return false;
        var previousLoan = lease.Id;
        RemoveProviderLease(lease);
        lease.FareQuote = fare;
        lease.FareHousehold = fare > 0 ? payer : Entity.Null;
        lease.FarePayment = -1;
        lease.FareRouteApproved = false;
        lease.Trace = default;
        lease.RecoveryKind = "";
        lease.ParkingCheck = InterruptedParking.None;
        lease.Id = token; lease.ReusedFrom = previousLoan; lease.PreviousRider = lease.Citizen; lease.PreviousCitizen = ProbeJournal.Key(lease.Citizen);
        lease.Citizen = citizen; lease.Actor = actor; lease.Home = home; lease.Destination = destination; lease.Purpose = purpose;
        lease.PreviousOwner = previous; lease.PreviousOwnerEnabled = EntityManager.IsComponentEnabled<BicycleOwner>(citizen);
        lease.PickupLane = EntityManager.GetComponentData<ParkedCar>(lease.Bike).m_Lane;
        lease.PickupPosition = EntityManager.GetComponentData<Transform>(lease.Bike).m_Position;
        lease.Rented = lease.Returning = lease.MovementObserved = lease.StopObserved = lease.WasDriving = lease.HomewardObserved = false;
        lease.RouteAccepted = lease.PlacementPending = false; lease.ServiceState = 0; lease.Operation = ""; lease.StartFrame = frame;
        lease.NativeReplans = 1; lease.RackHomePrepared=false;
        RegisterProviderLease(lease);
        var car = EntityManager.GetComponentData<PersonalCar>(lease.Bike);
        car.m_Keeper = citizen; car.m_State &= ~PersonalCarFlags.HomeTarget;
        EntityManager.SetComponentData(lease.Bike, car);
        EntityManager.SetComponentData(citizen, new BicycleOwner { m_Bicycle = lease.Bike });
        EntityManager.SetComponentEnabled<BicycleOwner>(citizen, true);
        RemoveCustodian(lease);
        path.m_State |= PathFlags.Obsolete; EntityManager.SetComponentData(actor, path);
        ServiceEvent("returned_offer", null, lease, "Existing parked bike offered to a different borrower");
        ProviderEvent("provider_offered", lease, frame, "Existing returned bike offered in place; original destination/purpose preserved, one native replan.");
        return true;
    }
    private bool ReturnDeclinedReuse(ProviderLease lease, uint frame)
    {
        if (!Live(lease.Bike) || !EntityManager.HasBuffer<Passenger>(lease.Bike) ||
            EntityManager.GetBuffer<Passenger>(lease.Bike, true).Length != 0 || !EntityManager.HasComponent<PersonalCar>(lease.Bike) ||
            EntityManager.GetComponentData<PersonalCar>(lease.Bike).m_Keeper != lease.Citizen) return false;
        if (!_fleets.MarkIdle(lease.Station.Fleet, lease.Id)) return false;
        lease.ServiceState = 5; AttachCustodian(lease); RestoreProviderBorrower(lease);
        lease.PlacementPending = false;
        lease.ServiceState = 1; lease.ReturnFrame = frame;
        IndexStationReturn(lease);
        ProviderEvent("provider_reuse_declined", lease, frame, "Unused offer retained at the same parking spot without a source refund.");
        return true;
    }
}
