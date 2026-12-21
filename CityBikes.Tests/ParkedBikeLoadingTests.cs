using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Entities;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    // Only the native custody, entity and ledger transitions are doubled here.
    private readonly List<ProviderLease> _removals = new();
    private static bool CanRemoveParkedBike(ProviderLease lease) => lease.Intact;
    private void RequestParkedRemoval(DistributionTour tour, ProviderLease lease) => _removals.Add(lease);
    private static bool RemovalConfirmed(ProviderLease lease) => lease.Removed;
    private static void LoadParkedBike(DistributionTour tour, ProviderLease lease) => lease.ServiceState = 4;
    private static void HoldUnconfirmedBike(DistributionTour tour, ProviderLease lease, bool expired)
    {
        lease.ServiceState = 6;
        lease.Operation = "";
        tour.PickupFailures++;
    }

    private static (BikeshareProbeSystem, DistributionTour, DistributionVanSystem) ParkedRound(int count, int atStop)
    {
        var service = new BikeshareProbeSystem();
        var tour = new DistributionTour { Id = "round", Capacity = count, LocalRound = true, Heavy = count > 8 };
        var transport = new DistributionVanSystem { StreetLoadingStop = true, LastBikeAtStop = atStop };
        transport.Trip.State = 2;
        transport.Trip.Van = new Entity { Index = 1 };
        transport.Trip.StreetDwell.Observe(100, true, 0, 0, 0);
        for (int i = 1; i <= count; i++)
        {
            var id = "parked-" + i;
            tour.Assets.Add(id);
            service._providerLeases[id] = new ProviderLease
                { Operation = tour.Id, ServiceState = 2, Target = new Entity { Index = i } };
        }
        return (service, tour, transport);
    }

    public static void TestParkedPickups(Action<bool, string> check)
    {
        foreach (int size in new[] { 1, 8, 17, 23, 120 })
        {
            var (service, tour, transport) = ParkedRound(size, size);
            check(service.BeginParkedPickups(tour, transport.Trip, transport, 128), "Arrived collector starts pickup");
            check(service._removals.Count == size && service.Cargo(tour).Count == 0,
                "Request every verified removal at this stop in a single tick, without early cargo");
            foreach (var item in service._removals) item.Removed = true;
            check(service.FinishPendingPickup(tour, transport, 192), "Confirm the complete stop on the next service update");
            check(service.Cargo(tour).Count == size && tour.State == 1 && tour.Index == size &&
                service._testDeliveries == 1 && transport.Trip.PickupStarted == null, "Route one verified load once");
            check(!service.FinishPendingPickup(tour, transport, 256) && service.Cargo(tour).Count == size,
                "A repeated service update cannot load the same credit twice");
        }
        {
            var (service, tour, transport) = ParkedRound(8, 5);
            service.BeginParkedPickups(tour, transport.Trip, transport, 128);
            check(service._removals.Count == 5, "Never remove a bike at another stop");
            for (int i = 1; i < 5; i++) service._removals[i].Removed = true;
            service.FinishPendingPickup(tour, transport, 192);
            check(service.Cargo(tour).Count == 4 && transport.Routes == 0 && tour.Index == 0,
                "Slow first removal does not delay verified siblings or lose the pending index");
            service._removals[0].Removed = true;
            service.FinishPendingPickup(tour, transport, 256);
            check(service.Cargo(tour).Count == 5 && transport.Routes == 1 && transport.Target.Index == 6,
                "Go to the next distinct stop only after confirming this batch");
        }
        foreach (var size in new[] { 8, 18 })
        {
            // The lane at the second rack was free at dispatch, but another
            // collector has claimed it while the first batch was loading.
            var (service, tour, transport) = ParkedRound(size, size - 3);
            transport.NextPickupUnavailable = true;
            service.BeginParkedPickups(tour, transport.Trip, transport, 128);
            foreach (var item in service._removals) item.Removed = true;
            service.FinishPendingPickup(tour, transport, 192);
            check(transport.Routes == 0 && transport.Trip.State == 2 && tour.State == 1 &&
                service._testDeliveries == 1 && service._testPlanningCalls == 0,
                "An unavailable next stop sends the partial load directly to delivery from the verified curb");
            check(service.Cargo(tour).Count == size - 3 &&
                service._providerLeases.Values.Count(lease => lease.ServiceState == 1) == 3 &&
                transport.Trip.StreetDwell.Expired(660, 546, 0),
                "Keep the confirmed load and street deadline and release only uncollected claims");
        }
        {
            var (service, tour, transport) = ParkedRound(8, 6);
            service.BeginParkedPickups(tour, transport.Trip, transport, 384);
            service._removals[1].Removed = service._removals[3].Removed = true;
            service.FinishPendingPickup(tour, transport, 512);
            check(service.Cargo(tour).Count == 2 && tour.PickupFailures == 4 &&
                service._testDeliveries == 1 && transport.Routes == 0 && service._providerLeases["parked-7"].ServiceState == 1,
                "Use the original curb deadline and leave once with only confirmed cargo");
        }
        foreach (var lost in new[] { true, false })
        {
            var (service, tour, transport) = ParkedRound(8, 8);
            service.BeginParkedPickups(tour, transport.Trip, transport, 128);
            foreach (var item in service._removals) item.Removed = true;
            if (lost) { transport.OnSite = false; transport.Trip.Van = default; }
            else transport.Trip.PickupStarted = null; // Reload without proof of continuous presence.
            service.FinishPendingPickup(tour, transport, 192);
            check(service.Cargo(tour).Count == 0 && tour.PickupFailures == 8 &&
                service._removals.All(l => l.ServiceState == 6), "Missing custody puts every unconfirmed removal on hold");
        }
        foreach (var invalidate in new Action<ProviderLease>[] { l => l.Operation = "other", l => l.Intact = false,
            l => l.NativeRecoveryPickup = true, l => l.StationStock = true, l => l.ServiceState = 1 })
        {
            var (service, tour, transport) = ParkedRound(8, 8);
            invalidate(service._providerLeases["parked-3"]);
            service.BeginParkedPickups(tour, transport.Trip, transport, 128);
            check(service._removals.Count == 2, "Stop the batch at a changed, foreign or non-rack claim");
        }
        {
            var (service, tour, transport) = ParkedRound(8, 8);
            tour.Capacity = 4;
            service._providerLeases["parked-1"].ServiceState = 4;
            tour.Index = 1;
            service.BeginParkedPickups(tour, transport.Trip, transport, 128);
            check(service._removals.Count == 3, "Never start a pickup beyond the remaining vehicle capacity");
        }
    }
}
