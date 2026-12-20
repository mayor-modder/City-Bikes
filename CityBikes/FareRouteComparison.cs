using System;
using System.Collections.Generic;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Routes;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private const int MaxFareRouteComparisons = 8;
    private const uint FareRouteTimeout = 512;
    private const float FareRouteOriginTolerance = 3f;
    private const PathMethod SharedBikeMethods = PathMethod.Bicycle | PathMethod.BicycleParking;

    private sealed class FareRouteComparison
    {
        internal ProviderLease Lease = null!;
        internal string OfferId = "";
        internal Entity Actor;
        internal Entity ActorTarget;
        internal Entity OriginLane;
        internal float3 OriginPosition;
        internal SetupQueueItem Alternative;
        internal PathInformation WithBikeResult;
        internal Entity WithBike;
        internal Entity WithoutBike;
        internal Entity PickupLane;
        internal float PickupDelta;
        internal float FareCost;
        internal uint Started;
    }

    private readonly List<FareRouteComparison> _fareRoutes = new(MaxFareRouteComparisons);
    private readonly List<Entity> _retiredFareRouteOwners = new(MaxFareRouteComparisons);

    private int FareRoutesInFlight => _fareRoutes.Count + _retiredFareRouteOwners.Count;

    private bool CanStartFareRoute(int fare) =>
        fare == 0 || FareRoutesInFlight + _offerBudget.Attempts < MaxFareRouteComparisons;

    private bool CaptureFareRoute(ref SetupQueueItem request, ProviderLease lease)
    {
        if (lease.FareQuote <= 0 || lease.FareRouteApproved || lease.Rented ||
            request.m_Owner == lease.Bike || (request.m_Parameters.m_Methods & SharedBikeMethods) != SharedBikeMethods)
            return false;

        var actor = request.m_Owner;
        var cost = lease.FareQuote * request.m_Parameters.m_Weights.money;
        if (cost == 0f)
        {
            lease.FareRouteApproved = true;
            return false;
        }

        SupersedeFareRoute(actor);

        var frame = _simulation.frameIndex;
        var target = EntityManager.HasComponent<Target>(actor)
            ? EntityManager.GetComponentData<Target>(actor).m_Target
            : Entity.Null;
        var state = EntityManager.HasComponent<PathOwner>(actor)
            ? EntityManager.GetComponentData<PathOwner>(actor).m_State
            : default;
        if (FareRoutesInFlight >= MaxFareRouteComparisons || !math.isfinite(cost) || cost < 0f ||
            RequiresGroupTravel(actor) || !Live(target) || Property(target) != lease.Destination ||
            !EntityManager.HasComponent<HumanCurrentLane>(actor) || !EntityManager.HasComponent<Transform>(actor) ||
            !EntityManager.HasBuffer<PathElement>(actor) || EntityManager.HasComponent<CurrentVehicle>(actor) ||
            request.m_Destination.m_Entity != target || !OwnsFareRoutePath(state) ||
            request.m_Origin.m_Type != SetupTargetType.CurrentLocation ||
            request.m_Destination.m_Type != SetupTargetType.CurrentLocation ||
            !MatchesFarePickup(request, lease))
        {
            // Keep the original trip alive when the priced alternative cannot be assessed.
            request = WithoutSharedBike(request);
            BeginProviderReturn(lease, frame, "Priced offer could not enter the native route comparison.");
            return true;
        }

        // Both searches use the resident's normal methods and preference weights. Use
        // stable edge costs and the same target setup rules, without either endpoint's
        // independent random offset, so those random differences do not decide the fare.
        var candidate = request;
        candidate.m_Parameters.m_PathfindFlags |= PathfindFlags.Stable;
        candidate.m_Origin.m_RandomCost = 0;
        candidate.m_Destination.m_RandomCost = 0;
        if (candidate.m_Origin.m_Entity == Entity.Null)
            candidate.m_Origin.m_Entity = actor;

        var work = new FareRouteComparison
        {
            Lease = lease,
            OfferId = lease.Id,
            Actor = actor,
            ActorTarget = target,
            OriginLane = EntityManager.GetComponentData<HumanCurrentLane>(actor).m_Lane,
            OriginPosition = EntityManager.GetComponentData<Transform>(actor).m_Position,
            Alternative = WithoutSharedBike(candidate),
            FareCost = cost,
            PickupLane = request.m_Parameters.m_ParkingTarget,
            PickupDelta = request.m_Parameters.m_ParkingDelta,
            Started = frame,
            WithBike = CreateFareRouteOwner()
        };
        candidate.m_Owner = work.WithBike;
        _fareRoutes.Add(work);
        request = candidate;
        return true;
    }

    private void SupersedeFareRoute(Entity actor)
    {
        for (var i = _fareRoutes.Count - 1; i >= 0; i--)
        {
            if (_fareRoutes[i].Actor != actor) continue;
            // A new native request owns this actor's Pending flag.
            RemoveFareRoute(i);
            return;
        }
    }

    private static bool OwnsFareRoutePath(PathFlags state) =>
        (state & (PathFlags.Pending | PathFlags.Obsolete | PathFlags.Append |
            PathFlags.AddDestination | PathFlags.Divert | PathFlags.DivertObsolete)) == PathFlags.Pending;

    private bool MatchesFarePickup(SetupQueueItem request, ProviderLease lease)
    {
        if (!EntityManager.HasComponent<ParkedCar>(lease.Bike)) return false;
        var parked = EntityManager.GetComponentData<ParkedCar>(lease.Bike);
        return parked.m_Lane != Entity.Null && request.m_Parameters.m_ParkingTarget == parked.m_Lane &&
            math.abs(request.m_Parameters.m_ParkingDelta - parked.m_CurvePosition) < 0.001f;
    }

    private static SetupQueueItem WithoutSharedBike(SetupQueueItem request)
    {
        request.m_Parameters.m_Methods &= ~SharedBikeMethods;
        request.m_Parameters.m_ParkingTarget = Entity.Null;
        request.m_Parameters.m_ParkingDelta = -1f;
        request.m_Parameters.m_ParkingSize = default;
        request.m_Parameters.m_MaxSpeed.x = 277.77777f;
        request.m_Parameters.m_IgnoredRules = default;
        request.m_Parameters.m_PathfindFlags &= ~PathfindFlags.ParkingReset;
        request.m_Destination.m_Methods &= ~SharedBikeMethods;
        request.m_Destination.m_RoadTypes &= ~RoadTypes.Bicycle;
        return request;
    }

    private Entity CreateFareRouteOwner()
    {
        // LivePath excludes this scratch owner from saves without entering ToolClearSystem's
        // Temp query. TrafficRoutesSystem also requires Route, which this owner lacks.
        var owner = EntityManager.CreateEntity(typeof(LivePath), typeof(PathOwner), typeof(PathInformation), typeof(PathElement));
        EntityManager.SetComponentData(owner, new PathOwner(PathFlags.Pending));
        return owner;
    }

    private void TickFareRouteComparisons()
    {
        for (var i = _retiredFareRouteOwners.Count - 1; i >= 0; i--)
        {
            var owner = _retiredFareRouteOwners[i];
            if (Live(owner) && !TryGetFareResult(owner, out _)) continue;
            if (Live(owner)) EntityManager.DestroyEntity(owner);
            _retiredFareRouteOwners.RemoveAt(i);
        }

        var frame = _simulation.frameIndex;
        for (var i = _fareRoutes.Count - 1; i >= 0; i--)
        {
            var work = _fareRoutes[i];
            var lease = work.Lease;
            var sameOffer = lease.Id == work.OfferId && lease.ServiceState == 0 && !lease.Returning && !lease.Rented;
            if (!sameOffer || !FareRouteStillValid(work) || unchecked(frame - work.Started) > FareRouteTimeout)
            {
                if (sameOffer)
                    BeginProviderReturn(lease, frame, "Priced route assessment expired or the trip changed before pickup.");
                ReleaseFareRoutePath(work.Actor);
                RemoveFareRoute(i);
                continue;
            }

            if (work.WithoutBike == Entity.Null)
            {
                if (!TryGetFareResult(work.WithBike, out var candidateResult)) continue;
                if (UsableFareResult(candidateResult) && (candidateResult.m_Methods & SharedBikeMethods) == 0)
                {
                    // The native winner already avoided the shared vehicle at zero fare.
                    BeginProviderReturn(lease, frame, "Native travel choice did not use the offered vehicle.");
                    ApplyFareRoute(work.Actor, work.WithBike, candidateResult);
                    RemoveFareRoute(i);
                    continue;
                }

                if (!UsableFareResult(candidateResult) || (candidateResult.m_Methods & PathMethod.Bicycle) == 0 ||
                    !UsesFarePickup(work.WithBike, work.PickupLane))
                {
                    BeginProviderReturn(lease, frame, "The native result could not verify the offered bike pickup.");
                    ReleaseFareRoutePath(work.Actor);
                    RemoveFareRoute(i);
                    continue;
                }

                work.WithBikeResult = candidateResult;
                work.WithoutBike = CreateFareRouteOwner();
                var alternative = work.Alternative;
                alternative.m_Owner = work.WithoutBike;
                _pathfind.GetQueue(this, 64).Enqueue(alternative);
                _pathfind.AddQueueWriter(default);
                continue;
            }

            if (!TryGetFareResult(work.WithoutBike, out var withoutBike)) continue;
            var withBike = work.WithBikeResult;
            var adjustedCost = withBike.m_TotalCost + work.FareCost;
            var alternativeUsable = UsableFareResult(withoutBike) &&
                withBike.m_Origin == withoutBike.m_Origin && withBike.m_Destination == withoutBike.m_Destination;
            var accept = alternativeUsable && math.isfinite(adjustedCost) &&
                adjustedCost < withoutBike.m_TotalCost;
            if (CityBikesDiagnostics.Enabled)
            {
                var verdict = accept ? "accepted" : alternativeUsable ? "alternative chosen" : "comparison unavailable";
                ProviderEvent("provider_fare_route", lease, frame, FormattableString.Invariant(
                    $"Bike cost {withBike.m_TotalCost:F3}, alternative cost {withoutBike.m_TotalCost:F3}, weighted fare {work.FareCost:F3}, verdict {verdict}."));
            }
            if (accept)
            {
                lease.FareRouteApproved = true;
                ApplyFareRoute(work.Actor, work.WithBike, withBike);
            }
            else
            {
                BeginProviderReturn(lease, frame, alternativeUsable
                    ? "Native travel choice selected the alternative after adding the quoted fare."
                    : "Native alternatives could not both be verified for a priced offer.");
                if (alternativeUsable) ApplyFareRoute(work.Actor, work.WithoutBike, withoutBike);
                else ReleaseFareRoutePath(work.Actor);
            }
            RemoveFareRoute(i);
        }
    }

    private bool FareRouteStillValid(FareRouteComparison work) =>
        Live(work.Actor) && LeaseActor(work.Lease) == work.Actor && !RequiresGroupTravel(work.Actor) &&
        !EntityManager.HasComponent<CurrentVehicle>(work.Actor) && EntityManager.HasComponent<Target>(work.Actor) &&
        EntityManager.GetComponentData<Target>(work.Actor).m_Target == work.ActorTarget &&
        EntityManager.HasComponent<HumanCurrentLane>(work.Actor) &&
        EntityManager.GetComponentData<HumanCurrentLane>(work.Actor).m_Lane == work.OriginLane &&
        EntityManager.HasComponent<Transform>(work.Actor) &&
        math.distancesq(EntityManager.GetComponentData<Transform>(work.Actor).m_Position, work.OriginPosition) <=
            FareRouteOriginTolerance * FareRouteOriginTolerance &&
        EntityManager.HasComponent<PathOwner>(work.Actor) && EntityManager.HasBuffer<PathElement>(work.Actor) &&
        OwnsFareRoutePath(EntityManager.GetComponentData<PathOwner>(work.Actor).m_State) &&
        Live(work.Lease.Bike) && HasCurrentFarePickup(work) &&
        EntityManager.HasComponent<PersonalCar>(work.Lease.Bike) &&
        EntityManager.GetComponentData<PersonalCar>(work.Lease.Bike).m_Keeper == work.Lease.Citizen &&
        Live(work.Lease.Citizen) &&
        EntityManager.HasComponent<TravelPurpose>(work.Lease.Citizen) &&
        EntityManager.GetComponentData<TravelPurpose>(work.Lease.Citizen).m_Purpose == work.Lease.Purpose &&
        EntityManager.HasComponent<BicycleOwner>(work.Lease.Citizen) &&
        EntityManager.IsComponentEnabled<BicycleOwner>(work.Lease.Citizen) &&
        EntityManager.GetComponentData<BicycleOwner>(work.Lease.Citizen).m_Bicycle == work.Lease.Bike;

    private bool UsesFarePickup(Entity result, Entity pickup)
    {
        var elements = EntityManager.GetBuffer<PathElement>(result, true);
        for (var i = 0; i < elements.Length; i++)
            if (elements[i].m_Target == pickup) return true;
        return false;
    }

    private bool HasCurrentFarePickup(FareRouteComparison work)
    {
        if (!EntityManager.HasComponent<ParkedCar>(work.Lease.Bike)) return false;
        var parked = EntityManager.GetComponentData<ParkedCar>(work.Lease.Bike);
        return parked.m_Lane == work.PickupLane && math.abs(parked.m_CurvePosition - work.PickupDelta) < 0.001f;
    }

    private bool TryGetFareResult(Entity owner, out PathInformation information)
    {
        information = default;
        if (!Live(owner) || (EntityManager.GetComponentData<PathOwner>(owner).m_State & PathFlags.Pending) != 0)
            return false;
        information = EntityManager.GetComponentData<PathInformation>(owner);
        return true;
    }

    private static bool UsableFareResult(PathInformation information) =>
        information.m_TotalCost >= 0f && math.isfinite(information.m_TotalCost) &&
        information.m_Origin != Entity.Null && information.m_Destination != Entity.Null;

    private void ApplyFareRoute(Entity actor, Entity result, PathInformation information)
    {
        // Native result delivery for a normal resident path replaces the buffer, resets
        // its cursor, clears Pending, and sets Updated for ResidentAI to consume.
        var destination = EntityManager.GetBuffer<PathElement>(actor);
        var source = EntityManager.GetBuffer<PathElement>(result, true);
        destination.CopyFrom(source);
        var path = EntityManager.GetComponentData<PathOwner>(actor);
        path.m_ElementIndex = 0;
        path.m_State &= ~(PathFlags.Pending | PathFlags.Failed | PathFlags.CachedObsolete);
        path.m_State |= destination.Length == 0 ? PathFlags.Updated | PathFlags.Failed : PathFlags.Updated;
        EntityManager.SetComponentData(actor, path);
        if (EntityManager.HasComponent<PathInformation>(actor))
        {
            information.m_State = EntityManager.GetComponentData<PathInformation>(actor).m_State & ~PathFlags.Pending;
            EntityManager.SetComponentData(actor, information);
        }
    }

    private void ReleaseFareRoutePath(Entity actor)
    {
        if (!Live(actor) || !EntityManager.HasComponent<PathOwner>(actor)) return;
        var path = EntityManager.GetComponentData<PathOwner>(actor);
        if ((path.m_State & PathFlags.Pending) == 0) return;
        path.m_State = (path.m_State & ~PathFlags.Pending) | PathFlags.Obsolete;
        EntityManager.SetComponentData(actor, path);
    }

    private void RemoveFareRoute(int index)
    {
        var work = _fareRoutes[index];
        _fareRoutes.RemoveAt(index);
        RetireFareRouteOwner(work.WithBike);
        RetireFareRouteOwner(work.WithoutBike);
    }

    private void RetireFareRouteOwner(Entity owner)
    {
        if (!Live(owner)) return;
        if ((EntityManager.GetComponentData<PathOwner>(owner).m_State & PathFlags.Pending) != 0)
            _retiredFareRouteOwners.Add(owner);
        else
            EntityManager.DestroyEntity(owner);
    }

    private void ResetFareRouteComparisons()
    {
        foreach (var work in _fareRoutes)
        {
            if (Live(work.WithBike)) EntityManager.DestroyEntity(work.WithBike);
            if (Live(work.WithoutBike)) EntityManager.DestroyEntity(work.WithoutBike);
        }
        foreach (var owner in _retiredFareRouteOwners)
            if (Live(owner)) EntityManager.DestroyEntity(owner);
        _fareRoutes.Clear();
        _retiredFareRouteOwners.Clear();
    }
}
