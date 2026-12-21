using System;
using System.Linq;
using System.Collections.Generic;
using Game.Vehicles;
namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private bool ReserveDestination(DistributionTour tour,ProviderStation destination,int count)
    {
        count = DistributionPolicy.DeliverySize(count, ReceivingSlots(destination, tour.Id));
        if(Cargo(tour).Any(l=>l.StationStock&&l.Station.Fleet.Epoch==destination.Fleet.Epoch)||
            count == 0)return false;
        var previous=Account(tour.DestinationEpoch);
        var reserved=destination.Inventory.HasInbound(tour.Id)?destination.Inventory.ResizeInbound(tour.Id,count):destination.Inventory.TryReserveInbound(tour.Id,count);
        if(!reserved)return false;
        if(previous!=destination)previous?.Inventory.CancelInbound(tour.Id);
        tour.DestinationEpoch=destination.Fleet.Epoch;
        return true;
    }
    private void RouteDelivery(DistributionTour tour,DistributionVanSystem transport,uint frame)
    {
        var cargo=Cargo(tour);
        if(cargo.Count==0){ReturnDepot(tour,transport);return;}
        tour.DeliveryPending=true;
        var trip=transport.Get(tour.Id);
        if(trip==null||!Live(trip.Van))return; // Existing recovery owns missing vehicles.
        transport.BeginCollectionPlanning(frame/512*512);
        var curbside = transport.AtStreetLoadingStop(trip);
        var leavingStreet = curbside && trip.StreetDwell.Expired(frame, DistributionVanSystem.PickupWaitLimit, 64);
        if(!transport.TryCollectionOrigin(trip,out var origin))
        {
            if (leavingStreet) { ReturnCargoToDepot(tour,transport,frame); return; }
            tour.RetryAt=frame+(curbside?64u:512u);tour.Reason="Waiting for verified van position; cargo retained";return;
        }
        var choice=ChooseDeliveryReceiver(tour,transport,origin,trip.Distance,frame,leavingStreet:leavingStreet);
        if(choice.Pending)
        {
            const string reason="Checking delivery route with free docks";
            if(curbside && tour.Reason!=reason)ServiceEvent("delivery_route_pending",tour,null,reason);
            tour.RetryAt=frame+(curbside?64u:128u);tour.Reason=reason;return;
        }
        var best=choice.Receiver==null?null:Account(choice.Receiver);
        var wider=choice.Wider;
        if(best==null||!ReserveDestination(tour,best,choice.Count))
        {
            const string reason="Waiting for a reachable station with a free dock";
            if(tour.Reason!=reason)ServiceEvent("delivery_waiting",tour,null,reason);
            tour.Reason=reason;ReturnCargoToDepot(tour,transport,frame);return;
        }
        var newlyWider=wider&&!tour.WiderDelivery;tour.WiderDelivery|=wider;
        if(newlyWider)ServiceEvent("delivery_fallback",tour,null,$"Wider delivery leg limited to {tour.FallbackDistance:F0}m");
        if(!transport.Route(tour.Id,best.Building))
        {tour.RetryAt=frame+1024;tour.Reason="Waiting for usable delivery van";return;}
        tour.DeliveryRouteStarted(frame);
        tour.Reason = choice.Count < cargo.Count ? "Delivering part of the load" :
            wider ? "Delivering vehicles using bounded fallback" : "Delivering vehicles";
    }
    private DeliveryReceiverChoice ChooseDeliveryReceiver(DistributionTour tour,DistributionVanSystem transport,
        CollectionAnchor origin,float travelled,uint frame,ProviderStation? plannedDepot=null,bool leavingStreet=false)
    {
        var cargo=Cargo(tour);CollectionAnchor? depot=null;
        var source=plannedDepot??Account(tour.SourceEpoch);
        if(Accessible(source)&&transport.TryCollectionAnchor(source!.Building,out var home))depot=home;
        var donors=new HashSet<string>(cargo.Where(l=>l.StationStock).Select(l=>l.Station.Fleet.Epoch));
        bool Eligible(ProviderStation s) => !donors.Contains(s.Fleet.Epoch) && tour.CanTryReceiver(s.Fleet.Epoch, frame) &&
            ReceivingSlots(s,tour.Id) > 0 &&
            (!tour.Heavy || transport.StationFitsTruck(s.Building)) &&
            (!_distributionCooldown.TryGetValue(s.Fleet.Epoch,out var until)||frame>=until);
        var original=Account(tour.DestinationEpoch);
        var depotKey=source?.Fleet.Epoch??"";
        if(tour.DeliverySearchDepot!=depotKey)
        {
            tour.DeliveryReceivers.Reset();
            tour.SearchingWiderDelivery=false;
            tour.DeliverySearchDepot=depotKey;
        }
        var costs=new List<DeliveryReceiverCandidate>();
        foreach (var epoch in tour.DeliveryReceivers.Batch(() => _stations.Values.Where(Eligible)
            .OrderBy(s => s == original ? 0 : 1)
            .ThenByDescending(s => DistributionPolicy.DeliverySize(cargo.Count, ReceivingSlots(s, tour.Id)))
            .ThenBy(s => Unity.Mathematics.math.distancesq(Position(s.Building), origin.Position))
            .ThenBy(s => s.Fleet.Epoch, StringComparer.Ordinal).Select(s => s.Fleet.Epoch)))
        {
            var station = Account(epoch);
            if (station == null || !Eligible(station)) continue;
            if(!transport.TryCollectionAnchor(station.Building,out var receiver))continue;
            var there=transport.CollectionRoadDistance(origin,receiver,tour.Heavy);
            var back=depot==null||!tour.LocalRound||tour.SearchingWiderDelivery?float.PositiveInfinity:
                transport.CollectionRoadDistance(receiver,depot,tour.Heavy);
            var fill=(float)(station.Inventory.Stored+station.Inventory.Inbound-station.Inventory.InboundFor(tour.Id))/station.Inventory.Capacity;
            var candidate=new DeliveryReceiverCandidate(station.Fleet.Epoch,ReceivingSlots(station,tour.Id),there,back,fill);
            costs.Add(candidate);
            // No other stop can outrank the reserved receiver with room for
            // everything. Keep the remaining path budget for other vehicles.
            if (DeliveryReceiverPolicy.CanUseAssigned(tour,candidate,cargo.Count,travelled)) break;
        }
        return DeliveryReceiverPolicy.ChoosePage(tour,costs,cargo.Count,travelled,frame,leavingStreet);
    }
    private void Unload(DistributionTour tour,DistributionVanSystem transport,uint frame)
    {
#if CITYBIKES_DEVELOPMENT
        using var fault=BeginFullReceiverFault(tour,transport);
#endif
        UnloadCore(tour,transport,frame);
    }
    private void UnloadCore(DistributionTour tour,DistributionVanSystem transport,uint frame)
    {
        var destination=Account(tour.DestinationEpoch);var trip=transport.Get(tour.Id)!;
        if(!Accessible(destination, tour.Id) || trip.Target != destination!.Building || !transport.Arrived(trip))
        {
            destination?.Inventory.CancelInbound(tour.Id);
            RouteDelivery(tour,transport,frame);
            return;
        }
        var cargo=Cargo(tour);
        if(cargo.Count==0){ReturnDepot(tour,transport);return;}
        if(cargo.Any(l=>l.StationStock&&l.Station.Fleet.Epoch==destination.Fleet.Epoch))
        {
            ServiceEvent("delivery_receiver_rejected",tour,null,"Collected station stock cannot be credited back to its donor; whole cargo retained for another receiver");
            RouteDelivery(tour,transport,frame);return;
        }
        // Recheck shared and physical capacity at the verified endpoint. A van
        // can use a newly free dock, but never another vehicle's reservation.
        if(!ReserveDestination(tour, destination, cargo.Count))
        {
            destination.Inventory.CancelInbound(tour.Id);
            ServiceEvent("delivery_blocked",tour,null,"No receiving space at arrival, all remaining cargo retained");
            _distributionCooldown[destination.Fleet.Epoch] = frame + 4096;
            RouteDelivery(tour,transport,frame);
            return;
        }
        int count = destination.Inventory.InboundFor(tour.Id);
        var batch = cargo.Take(count).ToArray();
        if (count != batch.Length ||
            !_fleets.CanDeliverBatch(batch.Select(l => Tuple.Create(l.Station.Fleet,l.Id)).ToArray(), destination.Fleet,tour.Id))
        {
            destination.Inventory.CancelInbound(tour.Id);
            tour.Reason = "Delivery manifest preflight failed, cargo retained";
            tour.RetryAt = frame + 4096;
            ServiceEvent("delivery_manifest_blocked",tour,null,tour.Reason);
            return;
        }
        foreach(var lease in batch)
        {
            ServiceEvent("delivery_ready", tour, lease, "Physical arrival and capacity for this stop verified");
            if(!_fleets.Deliver(lease.Station.Fleet,lease.Id,destination.Fleet,tour.Id))
            {
                destination.Inventory.CancelInbound(tour.Id);
                tour.Reason="Unexpected transfer refusal, exact remaining cargo retained";
                ServiceEvent("delivery_commit_failed",tour,lease,tour.Reason);
                tour.RetryAt = frame + 4096;
                return;
            }
            destination.LegacyQuarantined=false;
            RemoveCustodian(lease);
            RemoveProviderLease(lease);
            WriteProviderReceipt(lease, "delivery", destination);
            ServiceEvent("bike_delivered",tour,lease,"Confirmed native arrival and single source-to-destination stock transfer");
        }
        destination.Inventory.CancelInbound(tour.Id);
        if (Cargo(tour).Count == 0) { ReturnDepot(tour,transport); return; }
        ServiceEvent("delivery_remainder",tour,null,"Stop complete, remaining cargo stays aboard for the next receiver");
        tour.DestinationEpoch = "";
        tour.DeliveryReceivers.Reset();
        tour.SearchingWiderDelivery = false;
        RouteDelivery(tour,transport,frame);
    }
}
