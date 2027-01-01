using System;
using Bikeshareprototype;

internal static class DistributionLedgerTests
{
    public static void Run(Action<bool,string> check)
    {
        check(DistributionPolicy.OwnsClaim("new-tour","new-tour"), "current collector owns the claim");
        check(!DistributionPolicy.OwnsClaim("new-tour","old-tour"), "released stale tour cannot cancel or complete another collector's work");
        check(!DistributionPolicy.OwnsClaim("",""), "unclaimed asset is never owned by an empty operation");
        check(DistributionPolicy.RequiresPhysicalRecovery(true,false),"ridden history always requires physical recovery");
        check(DistributionPolicy.RequiresPhysicalRecovery(false,true),"unused remote reoffer still requires physical recovery");
        check(!DistributionPolicy.RequiresPhysicalRecovery(false,false),"unused original stored offer can refund after removal");
        var remoteBook=new ProviderFleetBook();var remoteSource=remoteBook.Open("remote-source",1);
        check(remoteBook.TryReserve(remoteSource,"first",out var initialRemote),"create original finite rental");
        check(remoteSource.Inventory.MarkRented(initialRemote)&&remoteBook.MarkIdle(remoteSource,initialRemote),"original rental completes remotely");
        check(remoteBook.TryReserveIdle(remoteSource,initialRemote,"second",out var offeredRemote),"same physical bike reoffered to second rider");
        check(remoteSource.Inventory.FreeDeliverySlots==1 && remoteSource.Inventory.HasDockForDelivery &&
            remoteSource.Inventory.TryReserveInbound("in-transit",1), "A reoffer at a rack leaves the source dock open to an incoming van");
        check(!remoteBook.ReconcileMissing(remoteSource,offeredRemote,remoteSource) &&
            remoteSource.Inventory.Stored==0 && remoteSource.Inventory.Inbound==1 && remoteBook.HasBorrower("second"),
            "A vanished rack offer cannot refund into a dock promised to a van");
        var reloadedOffers = ProviderInventory.Restore(remoteSource.Inventory.Snapshot());
        check(reloadedOffers.DockOffers==1 && reloadedOffers.HoldsOfferDock(offeredRemote),
            "A saved offer without a known rack origin conservatively holds its dock");
        reloadedOffers.RestoreInPlaceOffer(offeredRemote);
        reloadedOffers.RestoreInPlaceOffer(offeredRemote);
        check(reloadedOffers.DockOffers==0 && reloadedOffers.Offered==1 &&
            reloadedOffers.DeliverySlotsFor("in-transit")==1 && !reloadedOffers.HoldsOfferDock(offeredRemote),
            "Restoring a reused lease rebuilds the dock count once without changing rental or inbound counts");
        var dockOrigin = remoteBook.Open("ordinary-offer",1);
        check(remoteBook.TryReserve(dockOrigin,"third",out var stationOffer) &&
            dockOrigin.Inventory.DockOffers==1 && dockOrigin.Inventory.FreeDeliverySlots==0 &&
            !dockOrigin.Inventory.TryReserveInbound("no-space",1) &&
            remoteBook.ReconcileMissing(dockOrigin,stationOffer,dockOrigin) && dockOrigin.Inventory.Stored==1,
            "A station offer retains its own dock for withdrawal and blocks a conflicting delivery");
        remoteSource.Inventory.CancelInbound("in-transit");
        check(remoteBook.MarkRecoveryHeld(remoteSource,offeredRemote),"missing reused offer moves offered credit to held recovery");
        check(remoteSource.Inventory.Stored==0&&remoteSource.Inventory.Held==1&&!remoteBook.HasBorrower("second"),"missing remote offer cannot refund source and frees borrower");
        check(!remoteBook.TryReserve(remoteSource,"replacement",out _),"no source replacement before physical collection");
        check(!remoteBook.MarkRecoveryHeld(remoteSource,offeredRemote),"repeated missing callback cannot double-hold");
        check(remoteBook.MarkCargo(remoteSource,offeredRemote),"physical recovery moves the same held credit to cargo");
        check(!remoteBook.MarkRecoveryHeld(remoteSource,offeredRemote),"missing callback cannot steal cargo from its van");
        var remoteReceiver=remoteBook.Restore("remote-receiver","remote-receiver-epoch",new ProviderInventorySnapshot{Capacity=1,Balance=-1});
        check(remoteReceiver.Inventory.TryReserveInbound("recovery-tour",1)&&remoteBook.Deliver(remoteSource,offeredRemote,remoteReceiver,"recovery-tour"),"actual receiving arrival commits the recovered credit once");
        check(remoteSource.Inventory.FleetSize==0&&remoteReceiver.Inventory.Stored==1,"remote missing offer remains a single finite bike through delivery");
        var hubBook=new ProviderFleetBook();var hubDonor=hubBook.Open("hub-donor",4);
        var unfundedHub=hubBook.Restore("unfunded-hub","hub-epoch",new ProviderInventorySnapshot{Capacity=452,Balance=-452});
        check(unfundedHub.Inventory.Stored==0&&unfundedHub.Inventory.FleetSize==0,"Legacy hub starts with zero allocated shared bikes");
        check(unfundedHub.Inventory.TryReserveInbound("hub-transfer",4),"Zero-allocation hub can reserve space for a useful finite delivery");
        for(var n=0;n<4;n++)
        {
            check(hubBook.TryReserveStoredForCollection(hubDonor,"hub-asset-"+n,out var hubCredit)&&hubBook.MarkCargo(hubDonor,hubCredit),"Existing donor credit becomes physical cargo");
            check(hubBook.Deliver(hubDonor,hubCredit,unfundedHub,"hub-transfer"),"Physical delivery seeds legacy hub without fleet initialization");
        }
        check(hubDonor.Inventory.FleetSize+unfundedHub.Inventory.FleetSize==4&&unfundedHub.Inventory.Stored==4,"Hub delivery conserves the original four-bike fleet");
        var hubReload=new ProviderFleetBook().Restore("unfunded-hub","hub-epoch",unfundedHub.Inventory.Snapshot());
        check(hubReload.Inventory.FleetSize==4&&hubReload.Inventory.Stored==4&&hubReload.Inventory.Inbound==0,"Reload retains only delivered hub stock, not a new 452-bike allocation");
        check(hubReload.Inventory.TryReserve("new-hub-rider",out _),"Previously unfunded hub can lend its physically delivered stock");
        var legacyReturningBook=new ProviderFleetBook();var returningSource=legacyReturningBook.Open("returning-remote",1);
        legacyReturningBook.TryReserve(returningSource,"first",out var firstReturning);returningSource.Inventory.MarkRented(firstReturning);legacyReturningBook.MarkIdle(returningSource,firstReturning);
        legacyReturningBook.TryReserveIdle(returningSource,firstReturning,"second",out var returningRemote);returningSource.Inventory.MarkReturning(returningRemote);
        check(legacyReturningBook.MarkRecoveryHeld(returningSource,returningRemote)&&returningSource.Inventory.Stored==0&&returningSource.Inventory.Held==1,"legacy returning remote offer is recovered rather than refunded");
        check(DistributionPolicy.CanFaultGarage("fullReceiver",true,true,true,true),"full-garage fixture requires actual loaded arrival at own receiver");
        check(!DistributionPolicy.CanFaultGarage("fullReceiver",false,true,true,true),"stale session cannot inject occupancy");
        check(!DistributionPolicy.CanFaultGarage("fullReceiver",true,false,true,true),"foreign garage cannot be altered");
        check(!DistributionPolicy.CanFaultGarage("fullReceiver",true,true,false,true),"empty van cannot trigger occupancy fixture");
        check(!DistributionPolicy.CanFaultGarage("fullReceiver",true,true,true,false),"occupancy fixture waits for actual receiver arrival");
        check(!DistributionPolicy.CanFaultGarage("anything",true,true,true,true),"unknown action cannot inject occupancy");
        foreach (var kind in new[] { StopMarkerKind.Loading, StopMarkerKind.Recovery, StopMarkerKind.Area, StopMarkerKind.Estimate })
        foreach (var access in new[] { true, false })
        foreach (var simulate in new[] { true, false })
        {
            int components = 2 + (access ? 1 : 0) + (simulate ? 1 : 0);
            bool complete = access || kind == StopMarkerKind.Loading || kind == StopMarkerKind.Recovery;
            check(StopMarkerPolicy.Disposable(false, kind, true, access, simulate, components) == complete,
                "only complete unclaimed marker shapes can be swept");
            check(!StopMarkerPolicy.Disposable(true, kind, true, access, simulate, components),
                "a live lease, tour area or planning claim protects a helper");
            check(!StopMarkerPolicy.Disposable(false, kind, true, access, simulate, components + 1),
                "foreign components protect a marker");
            check(!StopMarkerPolicy.Disposable(false, StopMarkerKind.None, true, access, simulate, components) &&
                !StopMarkerPolicy.Disposable(false, kind | StopMarkerKind.Area | StopMarkerKind.Estimate, true, access, simulate, components),
                "missing or conflicting marker types are ambiguous");
            check(!StopMarkerPolicy.Disposable(false, kind, false, access, simulate, components),
                "invalid marker lacks its transform");
        }
        check(StopMarkerPolicy.Disposable(false, StopMarkerKind.Estimate, false, false, true, 5, true) &&
            !StopMarkerPolicy.Disposable(true, StopMarkerKind.Estimate, false, false, true, 5, true) &&
            !StopMarkerPolicy.Disposable(false, StopMarkerKind.Estimate, false, false, true, 6, true) &&
            !StopMarkerPolicy.Disposable(false, StopMarkerKind.Area, false, false, true, 5, true),
            "only a retired private path estimate with its exact request components can be swept");
        check(DistributionPolicy.ValidStationWalk(26,16,1,true),"linked station set back from the road can be supplied on foot");
        check(!DistributionPolicy.ValidStationWalk(26,16,1,false),"a nearby unrelated road cannot serve a station");
        check(!DistributionPolicy.ValidStationWalk(26,16,9,true),"a stacked road cannot serve the elevated platform");
        check(!DistributionPolicy.ValidStationWalk(110,16,0,true),"a relocated station cannot reuse its old link");
        check(!DistributionPolicy.ValidStationWalk(float.NaN,16,0,true) &&
            !DistributionPolicy.ValidStationWalk(26,float.PositiveInfinity,0,true),"invalid geometry cannot open a walking transfer");
        check(DistributionPolicy.ValidStationAccess(16,32),"native building front can connect across half road width");
        check(DistributionPolicy.ValidStationAccess(24.4f,32),"native 8.4m building connection allowance retained");
        check(!DistributionPolicy.ValidStationAccess(112,32),"100m transform move cannot reuse old road association");
        check(!DistributionPolicy.ValidStationAccess(float.NaN,32),"invalid front location rejects station access");
        check(!DistributionPolicy.ValidStationAccess(16,float.NaN),"unknown road width rejects station access");
        check(!DistributionPolicy.ValidStationAccess(16,-1),"negative road width cannot authorize access");
        check(DistributionPolicy.ValidStationAccess(40,80),"wide native road allows its physical half width");
        check(DistributionPolicy.CanFaultReceiver("moveReceiver",true,true,true,true),"explicit moved-receiver test requires a loaded delivery to its own station");
        check(DistributionPolicy.CanFaultReceiver("removeReceiver",true,true,true,true),"explicit removed-receiver test is admitted");
        check(!DistributionPolicy.CanFaultReceiver("removeReceiver",false,true,true,true),"stale session cannot mutate receiver");
        check(!DistributionPolicy.CanFaultReceiver("removeReceiver",true,false,true,true),"foreign building cannot be fault target");
        check(!DistributionPolicy.CanFaultReceiver("removeReceiver",true,true,false,true),"receiver fault waits for cargo");
        check(!DistributionPolicy.CanFaultReceiver("removeReceiver",true,true,true,false),"receiver fault cannot trigger during another pickup");
        check(!DistributionPolicy.CanFaultReceiver("anything",true,true,true,true),"unknown fault action cannot mutate receiver");
        const uint halfHour = BikeshareRentalHistory.TicksPerDay / 48;
        var progress = new VanProgressWatchdog(BikeshareRentalHistory.TicksPerDay);
        check(progress.Observe(100, 10, 20, 30), "finite native position initializes progress tracking");
        for (uint frame = 110; frame < 100 + halfHour; frame += 16)
            progress.Observe(frame, 10.9f, 20, 30);
        check(!progress.Expired(100 + halfHour, true, true, 0), "a normal traffic wait keeps its slot through the half-hour boundary");
        const uint overdue = 101 + halfHour;
        check(progress.Expired(overdue, true, true, 0), "reroutes and sub-metre movement cannot hold a dispatch slot for hours");
        check(!progress.Expired(overdue, false, true, 0), "progress timeout cannot delete a foreign vehicle");
        check(!progress.Expired(overdue, true, false, 0), "progress timeout needs current motion evidence");
        check(!progress.Expired(overdue, true, true, 4), "a moving truck keeps its manifest");
        check(!progress.Observe(overdue, float.NaN, 20, 30), "invalid position does not authorize retirement");
        progress.Observe(overdue, 12, 20, 30);
        check(!progress.Expired(overdue + 1, true, true, 0), "two metres of movement reset the progress timeout");
        var restoredProgress = new VanProgressWatchdog(BikeshareRentalHistory.TicksPerDay);
        restoredProgress.Restore(progress.Known, progress.Frame, progress.X, progress.Y, progress.Z);
        const uint afterLoad = overdue + halfHour + 1;
        check(restoredProgress.Expired(afterLoad, true, true, 0), "serialized progress anchor retains expiry across load");
        check(!restoredProgress.Expired(afterLoad - 1, true, true, 0), "restored timer starts at the last movement");
        check(!restoredProgress.Expired(afterLoad, true, true, float.NaN), "restored progress still requires finite motion evidence");
        var loadedProgress = new VanProgressWatchdog(BikeshareRentalHistory.TicksPerDay);
        check(!loadedProgress.Expired(900000, true, true, 0), "a missing movement anchor is not evidence of gridlock");
        loadedProgress.Observe(900000, 10, 20, 30);
        check(!loadedProgress.Expired(900001, true, true, 0), "a newly observed vehicle gets a full observation interval");
        check(DistributionPolicy.RetireTimedOutVan(true,true,0), "timed-out own stationary van clears the road while its manifest requires recovery");
        check(!DistributionPolicy.RetireTimedOutVan(false,true,0), "timeout cannot remove a foreign vehicle");
        check(!DistributionPolicy.RetireTimedOutVan(true,false,0), "unknown motion does not authorize timeout retirement");
        check(!DistributionPolicy.RetireTimedOutVan(true,true,4), "moving van uses ordinary reroute after timeout");
        check(!DistributionPolicy.RetireTimedOutVan(true,true,float.NaN), "invalid velocity cannot prove stationary");
        check(!DistributionPolicy.ValidOffStreetStop(false, 40, 10, 20, 20), "A public travel lane must pass separate curb checks");
        check(!DistributionPolicy.ValidOffStreetStop(true, 5, 10, 20, 20), "Building access must clear the road's full width");
        check(!DistributionPolicy.ValidOffStreetStop(true, 20, 10, 11, 19), "The complete vehicle must fit on the off-street lane");
        check(DistributionPolicy.ValidOffStreetStop(true, 20, 10, 14, 12), "A set-back building-owned car lane can serve a physical stop");
        check(!DistributionPolicy.ValidOffStreetStop(true, 25, float.PositiveInfinity, 14, 12), "Unknown road geometry cannot authorize a stop");
        check(!DistributionPolicy.ValidOffStreetStop(true, 30, 10, 14, 12, heavy: true), "A tractor and its trailer need more clearance than a van");
        check(DistributionPolicy.ValidOffStreetStop(true, 30, 10, 24, 25, heavy: true), "A full-size truck can use a sufficiently long and set-back lane");
        check(!DistributionPolicy.ValidLoadingArrival(false, 1), "A nearby travel lane cannot pass arrival verification");
        for (var legState = 0; legState <= 4; legState++)
            check(DistributionPolicy.CanRecheckStationArrival(legState, true, true, true, .6f) == (legState == 1 || legState == 2),
                "Only a driving or arrived leg can be rechecked on reload");
        check(!DistributionPolicy.CanRecheckStationArrival(2, false, true, true, .6f) &&
              !DistributionPolicy.CanRecheckStationArrival(2, true, false, true, .6f) &&
              !DistributionPolicy.CanRecheckStationArrival(2, true, true, false, .6f),
              "An unspawned van, changed destination or unfinished route cannot resume arrival");
        foreach (var delta in new[] { -.01f, 1.01f, float.NaN, float.PositiveInfinity })
            check(!DistributionPolicy.CanRecheckStationArrival(1, true, true, true, delta),
                "An invalid stop position cannot resume arrival");
        check(!DistributionPolicy.ValidLoadingArrival(true, 6), "The vehicle must physically reach the loading point");
        check(DistributionPolicy.ValidLoadingArrival(true, 2), "Arrival on the exact off-street lane can serve the stop");
        check(DistributionPolicy.ValidCurbArrival(true, true, 1.5f, 0),
            "A van or truck on the drive lane linked to its master endpoint can load at the curb");
        check(!DistributionPolicy.ValidCurbArrival(false, true, 1.5f, 0) &&
            !DistributionPolicy.ValidCurbArrival(true, false, 1.5f, 0),
            "Neither a nearby unrelated lane nor a different road can authorize a transfer");
        check(!DistributionPolicy.ValidCurbArrival(true, true, 7.5f, 0) &&
            !DistributionPolicy.ValidCurbArrival(true, true, 1.5f, 4) &&
            !DistributionPolicy.ValidCurbArrival(true, true, 1.5f, float.NaN),
            "Curb arrival requires both physical distances within tolerance");
        // A fresh route along the same lane can inherit EndReached from its pickup.
        check(DistributionPolicy.RecheckSameLaneEnd(1, true, false, 22.8f, .3f, .6f, .31f),
            "A stale arrival flag must not retire a van still at its pickup");
        check(DistributionPolicy.RecheckSameLaneEnd(1, true, false, 18f, .7f, .2f, .63f),
            "A reversed lane interval can also have travel left");
        check(!DistributionPolicy.RecheckSameLaneEnd(1, true, true, 12f, .3f, .6f, .4f),
            "A second premature arrival cannot postpone normal recovery");
        check(!DistributionPolicy.RecheckSameLaneEnd(1, true, false, 3f, .3f, .6f, .55f),
            "An arrival in range must undergo the usual physical stop check immediately");
        check(!DistributionPolicy.RecheckSameLaneEnd(2, true, false, 17f, .3f, .6f, .4f) &&
            !DistributionPolicy.RecheckSameLaneEnd(1, false, false, 17f, .3f, .6f, .4f),
            "Multiple lanes and other lanes do not qualify for a same-lane recheck");
        check(!DistributionPolicy.RecheckSameLaneEnd(1, true, false, 17f, .3f, .6f, .6f) &&
            !DistributionPolicy.RecheckSameLaneEnd(1, true, false, 17f, .3f, .6f, .7f) &&
            !DistributionPolicy.RecheckSameLaneEnd(1, true, false, 17f, .3f, .3f, .3f) &&
            !DistributionPolicy.RecheckSameLaneEnd(1, true, false, float.NaN, .3f, .6f, .4f) &&
            !DistributionPolicy.RecheckSameLaneEnd(1, true, false, float.PositiveInfinity, .3f, .6f, .4f) &&
            !DistributionPolicy.RecheckSameLaneEnd(1, true, false, 17f, .3f, .6f, float.NaN),
            "A finished or invalid segment must never postpone recovery");
        check(DistributionPolicy.ObsoleteRoute(false, true, false, false) == ObsoleteRouteAction.Replan,
            "A live collector keeps its first reserved pickup while the game replaces its invalidated path");
        check(DistributionPolicy.ObsoleteRoute(true, false, false, false) == ObsoleteRouteAction.Wait,
            "Pending paths must not launch a duplicate request or release the load");
        check(DistributionPolicy.ObsoleteRoute(true, false, true, false) == ObsoleteRouteAction.Wait,
            "Wait for the outstanding retry before deciding whether it failed");
        check(DistributionPolicy.ObsoleteRoute(false, true, true, false) == ObsoleteRouteAction.Fail,
            "A second invalidation on the same leg falls back to ordinary failure handling");
        check(DistributionPolicy.ObsoleteRoute(false, false, false, false) == ObsoleteRouteAction.Fail,
            "A cached flag alone cannot authorize a new native request");
        check(DistributionPolicy.ObsoleteRoute(false, true, false, true) == ObsoleteRouteAction.Fail,
            "An invalid path at the stop cannot restart its street loading deadline");
        var dwell = new LoadingDwell();
        dwell.Observe(100, true, 10, 0, 10);
        dwell.Observe(400, false, 10, 0, 10);
        check(!dwell.Expired(600, 546, 16), "street stop allows short service time");
        check(dwell.Expired(630, 546, 16), "queueing a departure does not reset the street deadline");
        dwell.Observe(631, false, 13, 0, 10);
        check(!dwell.Expired(800, 546, 16), "actual movement releases the street deadline");
        dwell.Observe(810, true, 13, 0, 10);
        check(!dwell.Expired(820, 546, 16), "the next stop starts a fresh deadline");
        check(DistributionPolicy.FinishPickup(true, true, false) == PickupCompletion.Load,
            "only a confirmed removal with the same van on site becomes cargo");
        check(DistributionPolicy.FinishPickup(false, true, false) == PickupCompletion.Wait,
            "native deletion can be awaited briefly");
        check(DistributionPolicy.FinishPickup(false, true, true) == PickupCompletion.Release,
            "an unfinished pickup releases the van at the cutoff");
        check(DistributionPolicy.FinishPickup(true, false, false) == PickupCompletion.Release,
            "late deletion after departure cannot become cargo");

        check(DistributionPolicy.ValidArrival(true, true, 2, 0), "matching endpoint arrival");
        check(!DistributionPolicy.ValidArrival(false, true, 2, 0), "wrong road association rejected");
        check(!DistributionPolicy.ValidArrival(true, false, 2, 0), "not at path end rejected");
        check(!DistributionPolicy.ValidArrival(true, true, 31, 0), "far endpoint rejected");
        check(!DistributionPolicy.ValidArrival(true, true, 2, 4), "moved target rejected");
        check(DistributionPolicy.ContinueRelief(3,10,20,60,true), "active relief continues beyond its trigger toward target");
        check(!DistributionPolicy.ContinueRelief(6,10,20,60,true), "relief finishes at target");
        check(!DistributionPolicy.ContinueRelief(3,10,20,60,false), "inactive station above shortage does not dispatch");
        check(CustodyProbePolicy.CanReconcileMissingBorrower(false,true,true,false,true,false), "empty orphan shared bike can be retained");
        check(!CustodyProbePolicy.CanReconcileMissingBorrower(true,true,true,false,true,false), "live borrower's bike stays reserved");
        check(!CustodyProbePolicy.CanReconcileMissingBorrower(false,true,true,false,false,false), "passenger blocks orphan collection");
        check(!CustodyProbePolicy.CanReconcileMissingBorrower(false,true,true,false,true,true), "foreign keeper blocks orphan collection");
        check(!CustodyProbePolicy.CanReconcileMissingBorrower(false,false,true,false,true,false), "moving orphan cannot be collected");
        check(DistributionPolicy.ValidRoadAccess(false,true,16.34f), "adjacent connected curb is valid within actual station road access radius");
        check(!DistributionPolicy.ValidRoadAccess(false,false,16.34f), "nearby disconnected road cannot serve the station");
        check(!DistributionPolicy.ValidRoadAccess(false,true,30.1f), "connected road beyond access radius rejected");
        var resized = new ProviderInventory(10);
        for (var i=0;i<8;i++) { resized.TryReserve("capacity-"+i,out var ct); resized.MarkRented(ct); }
        check(resized.TryReserveInbound("old-capacity",6),"reserve original storage space");
        resized.ResizeDockCapacity(3);
        check(resized.Capacity==3 && resized.FleetSize==10 && resized.Stored==2,"capacity reduction preserves finite outstanding fleet");
        check(resized.Inbound==0 && resized.FreeDeliverySlots==1,"capacity change releases stale space reservations");
        resized.ResizeDockCapacity(20);
        check(resized.FleetSize==10 && resized.Stored==2,"upgrading docks creates no bikes");
        check(ProviderInventory.Restore(resized.Snapshot()).FleetSize==10,"resized allocation survives save");
        var remote = new ProviderInventory(2);
        remote.TryReserve("away-one",out var remoteOne); remote.MarkRented(remoteOne); remote.MarkIdle(remoteOne);
        remote.TryReserve("away-two",out var remoteTwo); remote.MarkRented(remoteTwo); remote.MarkIdle(remoteTwo);
        check(remote.Stored==0 && remote.Idle==2 && remote.FreeDeliverySlots==2,"remote returned assets do not occupy their source's storage docks");
        check(remote.TryReserveInbound("collect-home",2),"all returned bikes can be reserved for collection back to their empty source");
        check(DistributionPolicy.PickupAllowance(true,true,20,0,8)==8,"night collection continues above stock target while returned bikes remain");
        check(DistributionPolicy.PickupAllowance(false,true,20,0,8)==0,"day collection still requires a shortage");
        check(DistributionPolicy.PickupAllowance(true,true,0,10,8)==0,"full receiving docks never accept a collection manifest");
        check(DistributionPolicy.DonorAllowance(0,3,8)==0,"donor rebalancing never fills stations above target just because night returns may");
        check(DistributionPolicy.DonorAllowance(6,2,8)==4,"returned pickups reduce donor surplus needed");
        var book = new ProviderFleetBook();
        var a = book.Open("a", 4); var b = book.Open("b", 2);
        check(book.TryReserve(a, "rider", out var token), "loan created");
        check(a.Inventory.MarkRented(token) && book.MarkHeld(a, token), "finished rental held");
        check(book.MarkIdle(a, token), "retained rental available locally");
        check(book.TryReserveIdle(a, token, "second", out var second), "second rider claims exact returned credit");
        check(!book.TryReserveIdle(a, token, "third", out _), "competing rider cannot claim twice");
        check(a.Inventory.MarkRented(second) && book.MarkHeld(a, second), "second rider finishes");
        check(book.MarkCargo(a, second), "only held asset becomes cargo");
        check(!book.Release(a, second), "cargo cannot be refunded");
        check(!b.Inventory.TryReserveInbound("tour", 1), "full destination cannot reserve space");
        check(book.TryReserve(b, "away", out var outgoing) && b.Inventory.MarkRented(outgoing), "destination vacancy");
        check(b.Inventory.TryReserveInbound("tour", 1), "reserve one vacancy");
        check(!b.Inventory.TryReserveInbound("competitor", 1), "inbound capacity cannot be overbooked");
        check(book.Deliver(a, second, b, "tour"), "reserved delivery commits");
        check(!book.Deliver(a, second, b, "tour"), "duplicate delivery cannot mint");
        check(a.Inventory.FleetSize + b.Inventory.FleetSize == 6, "network total invariant");
        check(b.Inventory.Inbound == 0 && b.Inventory.Stored == 2, "one reservation consumed by one delivery");
        check(book.TryReserveStoredForCollection(a, "donor-load", out var donorToken), "reserve donor stock without loading it");
        check(a.Inventory.State(donorToken)==4 && a.Inventory.Cargo==0, "donor stock held until physical van arrival");
        check(book.Release(a, donorToken), "cancelled donor pickup restores exact stock");
        var snapshot = a.Inventory.Snapshot();
        var restored = ProviderInventory.Restore(snapshot);
        check(restored.FleetSize == a.Inventory.FleetSize && restored.Stored == a.Inventory.Stored, "snapshot preserves transferred allocation");
        check(book.TryReserveStoredCargo(a, "transfer", out var cargo), "surplus stored asset loaded transactionally");
        check(!book.TryReserveStoredCargo(a, "transfer", out _), "operation identity is unique");
        check(book.Deliver(a, cargo, a), "same-source cargo return supported");
        check(a.Inventory.FleetSize + b.Inventory.FleetSize == 6, "same-source delivery conserves");
        var reserved = new ProviderInventory(2);
        reserved.TryReserve("departing", out var departing);
        reserved.MarkRented(departing);
        check(reserved.TryReserveInbound("in-flight", 1), "reserve vacancy before borrower returns");
        reserved.Release(departing);
        check(ProviderInventory.Restore(reserved.Snapshot()).Inbound == 1, "save can preserve now-blocked delivery reservation");
        var cleanup = new ProviderInventory(2);
        cleanup.TryReserve("still-cleaning", out var cleanupToken);
        cleanup.MarkReturning(cleanupToken);
        var restoredCleanup = ProviderInventory.Restore(cleanup.Snapshot());
        check(!restoredCleanup.TryReserve("still-cleaning", out _), "reload preserves borrower exclusivity while native cleanup is pending");
        var blockedBook = new ProviderFleetBook(); var blockedSource=blockedBook.Open("blocked-source",1); var blockedDestination=blockedBook.Open("blocked-destination",1);
        blockedBook.TryReserveStoredCargo(blockedSource,"blocked-cargo",out var blockedCargo);
        blockedBook.TryReserve(blockedDestination,"returning-rider",out var blockedRental); blockedDestination.Inventory.MarkRented(blockedRental);
        blockedDestination.Inventory.TryReserveInbound("stale-inbound",1); blockedBook.Release(blockedDestination,blockedRental);
        check(!blockedBook.Deliver(blockedSource,blockedCargo,blockedDestination,"stale-inbound"),"a stale incoming reservation cannot overfill a now-full dock");
        check(blockedSource.Inventory.Cargo==1 && blockedDestination.Inventory.Stored==1,"refused full-dock delivery retains the original cargo and stock");
        var homeBook=new ProviderFleetBook();var emptyHome=homeBook.Open("empty-home",2);
        homeBook.TryReserve(emptyHome,"home-rider-one",out var homeOne);emptyHome.Inventory.MarkRented(homeOne);homeBook.MarkIdle(emptyHome,homeOne);
        homeBook.TryReserve(emptyHome,"home-rider-two",out var homeTwo);emptyHome.Inventory.MarkRented(homeTwo);homeBook.MarkIdle(emptyHome,homeTwo);
        check(emptyHome.Inventory.TryReserveInbound("home-tour",2),"empty original station reserves docks before remote idle assets are held");
        homeBook.MarkHeld(emptyHome,homeOne);homeBook.MarkCargo(emptyHome,homeOne);homeBook.MarkHeld(emptyHome,homeTwo);homeBook.MarkCargo(emptyHome,homeTwo);
        check(homeBook.Deliver(emptyHome,homeOne,emptyHome,"home-tour") && homeBook.Deliver(emptyHome,homeTwo,emptyHome,"home-tour"),"all remotely returned bikes can physically come back to their original account");
        check(emptyHome.Inventory.Stored==2 && emptyHome.Inventory.FleetSize==2 && emptyHome.Inventory.Inbound==0,"collecting all returns restores exactly the original finite stock");
        var c = new ProviderInventory(1);
        check(c.TryReserve("x", out var t), "reserve restoration fixture");
        c.MarkRented(t);
        var state = c.Snapshot();
        state.Entries.Add(state.Entries[0]);
        var rejected = false;
        try { ProviderInventory.Restore(state); } catch (ArgumentException) { rejected = true; }
        check(rejected, "duplicate snapshot tokens rejected");
        check(DistributionPolicy.IsNight(1, 1, 5) && !DistributionPolicy.IsNight(5, 1, 5), "half-open overnight window");
        check(DistributionPolicy.IsNight(23, 22, 5) && DistributionPolicy.IsNight(2,22,5), "midnight wrap");
        check(!DistributionPolicy.IsNight(12,22,5), "day excluded");
        check(DistributionPolicy.VanCapacity == 16 && typeof(DistributionSettings).GetField("vanCapacity") == null,
            "Vans hold 16 vehicles regardless of the city's old capacity setting");
        check(DistributionPolicy.DayReliefTrigger(true, 20, 60) == 30 &&
            DistributionPolicy.DayReliefTrigger(false, 20, 60) == 20 &&
            DistributionPolicy.DayReliefTrigger(true, 15, 25) == 25 &&
            DistributionPolicy.DayReliefTrigger(true, 35, 60) == 35,
            "Underground relief starts at 30 percent or a higher configured trigger and honors lower stock targets");
        check(DistributionPolicy.DayRefillPriority(true, 0, 400, 30) == 0 &&
            DistributionPolicy.DayRefillPriority(true, 60, 400, 30) == 1 &&
            DistributionPolicy.DayRefillPriority(true, 120, 400, 30) == 2 &&
            DistributionPolicy.DayRefillPriority(false, 0, 16, 20) == 0 &&
            DistributionPolicy.DayRefillPriority(false, 1, 16, 20) == 2,
            "Empty stations go first and low underground hubs go before ordinary refills");
        check(DistributionPolicy.RefillLoadLimit(true, false, 90) == 60 &&
            DistributionPolicy.RefillLoadLimit(true, false, 16) == 16 &&
            DistributionPolicy.RefillLoadLimit(true, true, 90) == 90 &&
            DistributionPolicy.RefillLoadLimit(false, false, 90) == 90,
            "Daytime underground loads respect the 60-bike cap and collector capacity, including top-ups");
        check(DistributionPolicy.Target(10,false,60,80)==6, "day relief target");
        check(DistributionPolicy.NeedsRelief(1,10,20) && !DistributionPolicy.NeedsRelief(2,10,20), "strict threshold prevents churn");
    }
}
