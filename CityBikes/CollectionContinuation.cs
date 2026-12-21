namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    // Keep planning continuations ahead of a previously handled transport failure.
    // Missing vehicles still take recovery priority over planning.
    private bool ResumeTourWork(DistributionTour tour,DistributionTrip trip,DistributionVanSystem transport,uint frame)
    {
        if(DistributionPolicy.MissingCollector(Live(trip.Van),trip.State)){HandleRouteFailure(tour,trip,transport,frame);return true;}
        if(tour.State==0&&tour.PickupPlanning){NextPickup(tour,transport,frame);return true;}
        if(tour.State==1&&tour.DeliveryPending){RouteDelivery(tour,transport,frame);return true;}
        if(trip.State==3){HandleRouteFailure(tour,trip,transport,frame);return true;}
        return false;
    }
    private void NextPickup(DistributionTour t,DistributionVanSystem transport,uint frame)
    {
        if(!_distribution.enabled)CancelUnloaded(t);
        while(t.Index<t.Assets.Count&&(!_providerLeases.TryGetValue(t.Assets[t.Index],out var l)||l.ServiceState!=2||!DistributionPolicy.OwnsClaim(l.Operation,t.Id)))t.Index++;
        var trip = transport.Get(t.Id);
        var curbside = trip != null && transport.AtStreetLoadingStop(trip);
        if(t.Index<t.Assets.Count&&_distribution.enabled)
        {
            var target = PickupTarget(_providerLeases[t.Assets[t.Index]]);
            if (trip != null && transport.AtPickup(trip, target))
            {
                t.PickupPlanning = false;
                return;
            }
            if(t.LocalRound&&!RemainingCollectionFits(t,transport,frame,out var pending))
            {
                if (pending && !curbside) { t.PickupPlanning = true; t.RetryAt = frame + 128; return; }
                t.PickupPlanning=false;t.PickupFailures++;CancelUnloaded(t);t.State=1;
                ServiceEvent("collection_budget_exhausted",t,null,pending
                    ? "Remaining pickup routes are pending; leaving the street stop with the confirmed load"
                    : "Remaining pickups no longer fit the saved area or trip budget; delivering surviving cargo");
                RouteDelivery(t,transport,frame);return;
            }
            t.PickupPlanning=false;
            // Only attempt an extra stop with cargo if its access is still
            // usable. Losing that stop must not invalidate the current one.
            bool canDeliver = trip != null && trip.State == 2 && Cargo(t).Count > 0 &&
                transport.AtRecordedLoadingPoint(trip);
            if (transport.Route(t.Id, target, optionalPickup: canDeliver)) return;
            if (!canDeliver) { t.RetryAt = frame + 512; return; }
            t.PickupFailures++;
            ServiceEvent("pickup_skipped", t, null, "Next stop unavailable at departure; delivering confirmed cargo");
            LeaveLoadingStop(t, transport, frame);
        }
        else
        {
            // Top-up estimates may outlive the failed route that led here. Keep
            // ownership of the next update until planning chooses pickup or delivery.
            t.PickupPlanning=true;
            if (!curbside && TryRoundTopUp(t,transport,frame))
            {
                if(t.Index<t.Assets.Count)NextPickup(t,transport,frame);
                return;
            }
            t.PickupPlanning=false;t.State=1;RouteDelivery(t,transport,frame);
        }
    }
}
