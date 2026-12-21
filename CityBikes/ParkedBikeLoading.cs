namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    // The route groups bikes by stop. Recheck each claim at the actual endpoint
    // before requesting native removal. Index stays at the first pending pickup.
    private bool BeginParkedPickups(DistributionTour tour, DistributionTrip trip, DistributionVanSystem transport, uint frame)
    {
        int room = tour.Capacity - Cargo(tour).Count;
        bool started = false;
        for (int index = tour.Index; index < tour.Assets.Count && room > 0; index++)
        {
            if (!_providerLeases.TryGetValue(tour.Assets[index], out var lease) ||
                lease.ServiceState != 2 || lease.StationStock || lease.NativeRecoveryPickup ||
                !DistributionPolicy.OwnsClaim(lease.Operation, tour.Id) || !CanRemoveParkedBike(lease) ||
                !transport.AtPickup(trip, lease.Bike)) break;

            trip.PickupStarted ??= frame;
            lease.ServiceState = 3;
            RequestParkedRemoval(tour, lease);
            started = true;
            room--;
        }
        return started;
    }

    private bool FinishPendingPickup(DistributionTour tour, DistributionVanSystem transport, uint frame)
    {
        var trip = transport.Get(tour.Id);
        bool found = false, onSite = false, expired = false, waiting = false, abandoned = false;
        for (int index = tour.Index; index < tour.Assets.Count; index++)
        {
            if (!_providerLeases.TryGetValue(tour.Assets[index], out var lease) || lease.ServiceState != 3 ||
                !DistributionPolicy.OwnsClaim(lease.Operation, tour.Id)) continue;

            if (!found)
            {
                found = true;
                onSite = trip != null && trip.PickupStarted.HasValue && transport.AtRecordedLoadingPoint(trip);
                expired = trip?.PickupStarted is uint started &&
                    (unchecked(frame - started) >= DistributionVanSystem.PickupWaitLimit ||
                     trip.StreetDwell.Expired(frame, DistributionVanSystem.PickupWaitLimit, 0));
            }

            switch (DistributionPolicy.FinishPickup(RemovalConfirmed(lease), onSite, expired))
            {
                case PickupCompletion.Wait:
                    waiting = true;
                    break;
                case PickupCompletion.Load:
                    LoadParkedBike(tour, lease);
                    break;
                case PickupCompletion.Release:
                    HoldUnconfirmedBike(tour, lease, expired);
                    abandoned = true;
                    break;
            }
        }

        if (!found) return false;
        // Do not route away, clear the timer or advance past an outstanding
        // removal. Already credited siblings will be skipped on the next pass.
        if (waiting) return true;
        if (trip == null) return false;
        trip.PickupStarted = null;
        if (!transport.OwnsVehicle(trip)) return false;
        if (abandoned) LeaveLoadingStop(tour, transport, frame);
        else NextPickup(tour, transport, frame);
        return true;
    }

    private void LeaveLoadingStop(DistributionTour tour, DistributionVanSystem transport, uint frame)
    {
        CancelUnloaded(tour);
        tour.State = 1;
        tour.PickupPlanning = false;
        RouteDelivery(tour, transport, frame);
    }
}
