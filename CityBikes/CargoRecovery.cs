using System;
using System.Collections.Generic;
using System.Linq;
using Game.Simulation;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private const string RecoverySuspended =
        "Recovery paused after six failed trips. Check access, then use Apply to this city to retry.";

    private void FailedRecovery(DistributionTour tour, string depot, uint frame)
    {
        Account(tour.DestinationEpoch)?.Inventory.CancelInbound(tour.Id);
        tour.FailedRecoveryDepot = depot;
        tour.FailedRecoveryAt = frame;
        tour.PendingDepotEpoch = "";
        tour.RecoveryDepotCursor = 0;
        tour.DeliveryReceivers.Reset();
        tour.SearchingWiderDelivery = false;
        tour.RetryAt = unchecked(frame + tour.Progress.RecordFailure());
        tour.Reason = tour.Progress.Suspended ? RecoverySuspended :
            $"Recovery attempt {tour.Progress.failures} failed. Waiting before trying another depot.";
        if (tour.Progress.Suspended) ServiceEvent("recovery_suspended",tour,null,tour.Reason);
    }

    // Run independently of free collector slots. A dock shortage, pending path,
    // occupied lane or failed route is never proof that the cargo was lost.
    private void CheckRecoveryAccess(DistributionTour tour, DistributionVanSystem transport, uint frame)
    {
        tour.PickupAccessChecked = false;
        var progress = tour.Progress;
        if (tour.State != 3 || transport.Get(tour.Id) != null || LoadingPending(tour))
        {
            progress.ClearAccessClock();
            return;
        }
        var cargo = Cargo(tour);
        if (cargo.Count == 0 || !EnsureRecoveryPoint(tour))
        {
            progress.ClearAccessClock();
            return;
        }
        var day = (uint)TimeSystem.kTicksPerDay;
        CargoDepotPolicy.TryUseVan(tour, cargo.Count, DistributionPolicy.VanCapacity);
        // Invalidate the negative cache for the final check. A repaired curb
        // on the deadline must save the load, even with a cached miss.
        if (progress.Age(frame) >= day) transport.ForgetRecoveryAccess(tour.Recovery);
        bool available = HasCargoStop(tour,transport);
        bool hadOutage = progress.blocked;
        bool expired = progress.ObserveAccess(available,frame,day);
        if (available)
        {
            if (hadOutage) tour.RetryAt = frame;
            if (progress.Suspended) { tour.Reason = RecoverySuspended; return; }
            tour.PickupAccessChecked = true;
            return;
        }
        if (!hadOutage) ServiceEvent("cargo_access_lost",tour,null,tour.Reason);
        if (expired) RetireStrandedCargo(tour, cargo, transport, frame);
    }

    // A missing vehicle, a broken save reference or an incomplete pickup alone
    // can never destroy a credit. Check the entire remaining load first.
    private void RetireStrandedCargo(DistributionTour tour, List<ProviderLease> cargo,
        DistributionVanSystem transport, uint frame)
    {
        if (!tour.Progress.blocked || tour.Progress.Age(frame) < (uint)TimeSystem.kTicksPerDay ||
            tour.State != 3 || transport.Get(tour.Id) != null || !tour.RecoveryPositionKnown ||
            !EnsureRecoveryPoint(tour) || cargo.Count == 0 || cargo.Count > tour.Capacity ||
            cargo.Any(l => l.Operation != tour.Id || l.ServiceState != 4 || EntityManager.Exists(l.Bike) ||
                string.IsNullOrEmpty(l.AssetId) || !_fleets.OwnsCargo(l.Station.Fleet, l.Id)) ||
            cargo.Select(l => l.AssetId).Distinct().Count() != cargo.Count ||
            _providerLeases.Values.Count(l => l.Operation == tour.Id) != cargo.Count)
        {
            tour.Reason = "Cargo identity requires review. No vehicles retired.";
            return;
        }
        var ids = new HashSet<string>(cargo.Select(l => l.Id));
        if (_tours.Values.Any(other => other != tour && other.Assets.Any(ids.Contains)))
        {
            tour.Reason = "Conflicting cargo claims. No vehicles retired.";
            return;
        }

        Account(tour.DestinationEpoch)?.Inventory.CancelInbound(tour.Id);
        tour.DestinationEpoch = "";
        const string reason = "No safe pickup for 24 in-game hours";
        foreach (var lease in cargo)
        {
            ServiceEvent("cargo_retirement_ready",tour,lease,reason);
            if (!_fleets.RetireCargo(lease.Station.Fleet,lease.Id))
                throw new InvalidOperationException("Could not retire a verified cargo credit");
            RemoveProviderLease(lease);
            RemoveCustodian(lease);
            WriteProviderReceipt(lease, "retired");
            ServiceEvent("cargo_retired",tour,lease,reason);
        }
        RecheckReleasedStop(tour.Recovery);
        transport.ReleaseCollectionArea(tour.CollectionArea);
        _tours.Remove(tour.Id);
        Mod.Log.Info($"City Bikes retired {cargo.Count} stranded vehicles after 24 in-game hours without a safe pickup.");
    }
}
