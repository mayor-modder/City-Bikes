using System.Collections.Generic;
using System.Linq;
using Game.Objects;
using Unity.Mathematics;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private readonly List<ProviderStation> _isolatedStations = new List<ProviderStation>();
    private readonly Dictionary<ProviderStation,int> _cargoDockPriority = new Dictionary<ProviderStation,int>();
    private uint _cargoPriorityFrame, _firstCargoPlan;
    private bool HasCargoStop(DistributionTour tour, DistributionVanSystem transport)
    {
        if (!transport.TryCollectionAnchor(tour.Recovery, out var origin))
        {
            tour.Reason = "No verified loading lane at the saved cargo position";
            return false;
        }
        if (tour.Heavy && !transport.CanAnchorTruck(origin))
        {
            tour.Reason = "Cargo requires a truck but its location has no accessible truck stop";
            return false;
        }
        return true;
    }

    // An unserved station gets first choice of already-confirmed noncargo
    // losses. No parked bike is removed and no van manifest can enter this path.
    private ProviderStation? IsolatedRefill()
    {
        ProviderStation? best = null;
        float lowest = 1;
        foreach (var station in _isolatedStations)
        {
            var stock = station.Inventory;
            if (!station.Ready || station.LegacyQuarantined || station.LocalParkingHolds > 0 ||
                !Live(station.Building) || stock.FreeDeliverySlots < 1 ||
                SupplyAt(station) + stock.Inbound >= DistributionPolicy.Target(stock.Capacity, false,
                    _distribution.dayTargetPercent, _distribution.nightTargetPercent)) continue;
            float fill = (float)(SupplyAt(station) + stock.Inbound) / stock.Capacity;
            if (fill >= lowest || Accessible(station) || PhysicalSlots(station, "") < 1) continue;
            best = station;
            lowest = fill;
        }
        return best;
    }

    // A confirmed loss may otherwise consume every newly vacated dock before
    // asynchronous path costs can return. Give a waiting load a brief chance at
    // one nearby station without changing inbound reservations or stock.
    private void UpdateCargoDockPriority(DistributionVanSystem transport, uint frame)
    {
        _cargoDockPriority.Clear();
        if (_cargoPriorityFrame == 0) _firstCargoPlan = frame;
        _cargoPriorityFrame = frame;
        foreach (var tour in _tours.Values.OrderByDescending(t => t.Assets.Count))
        {
            if (tour.State != 3 || !tour.PickupAccessChecked ||
                (tour.Progress.failures > 0 && DistributionPolicy.RetryPending(frame,tour.RetryAt)) ||
                transport.Get(tour.Id) != null || !tour.RecoveryPositionKnown ||
                !Live(tour.Recovery) || !EntityManager.HasComponent<CityBikesRecoveryPoint>(tour.Recovery)) continue;
            RunTourWork(tour, frame, () => PlanCargoDocks(tour, transport));
        }
    }

    private void PlanCargoDocks(DistributionTour tour, DistributionVanSystem transport)
    {
        var cargo = Cargo(tour);
        if (cargo.Count == 0) return;
        var range = tour.FallbackDistance > 0 ? tour.FallbackDistance : 1500f;
        var bestDistance = range * range;
        int bestBatch = 0;
        ProviderStation? best = null;
        foreach (var station in _stations.Values)
        {
            var stock = station.Inventory;
            if (!station.Ready || station.LegacyQuarantined || stock.Inbound != 0 ||
                _cargoDockPriority.ContainsKey(station) || stock.Capacity < 2 ||
                stock.Stored * 2 < stock.Capacity || !Live(station.Building) ||
                !EntityManager.HasComponent<Transform>(station.Building)) continue;
            var distance = math.distancesq(Position(station.Building), tour.RecoveryPosition);
            if (!(distance < range * range) || (stock.FreeDeliverySlots == 0 && distance >= bestDistance) ||
                cargo.Any(l => l.StationStock && l.Station == station) || !Accessible(station) ||
                tour.Heavy && !transport.StationFitsTruck(station.Building)) continue;
            // While asynchronous route costs are pending, allow the actual
            // open dock to survive a pass of missing-credit reconciliation.
            int slots = stock.FreeDeliverySlots > 0 ? PhysicalSlots(station, tour.Id) : 0;
            int batch = DistributionPolicy.DeliverySize(cargo.Count, slots);
            if (!CargoDepotPolicy.PreferDock(batch, distance, bestBatch, bestDistance)) continue;
            best = station;
            bestDistance = distance;
            bestBatch = batch;
        }
        if (best != null) _cargoDockPriority[best] = math.min(cargo.Count, best.Inventory.Capacity / 2);
    }
    private bool MayUseFreeDock(ProviderStation station)
    {
        var inventory = station.Inventory;
        int free = inventory.FreeDeliverySlots;
        if (free <= 0 || station.LocalParkingHolds > 0) return false;
        // An empty ledger slot may already be occupied by a real parked bike.
        // Use the same source occupancy that protects new rentals.
        var physical = inventory.Capacity - inventory.Stored - inventory.Inbound;
        foreach (var pickup in station.Pickups)
            if ((pickup.Garage || station.Sidewalk != null) &&
                (physical -= SourceOccupancy(pickup.Lane)) <= 0) return false;
        if (!_cargoDockPriority.TryGetValue(station, out int priority)) return true;
        return CargoDepotPolicy.MayUseDock(free, priority, inventory.Stored, inventory.Capacity,
            _simulation.frameIndex, _cargoPriorityFrame, _firstCargoPlan);
    }
}
