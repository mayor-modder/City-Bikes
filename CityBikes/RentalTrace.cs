using System;
using Game.Citizens;
using Game.Creatures;
using Game.Vehicles;

namespace Bikeshareprototype;

[Flags]
internal enum RentalObservation
{
    None = 0, Parked = 1, Rack = 2, Empty = 4, Paired = 8, AtHome = 16,
    Homeward = 32, HomeTarget = 64, ActorInVehicle = 128, Unstable = 256,
    ActorKnown = 512, PassengerCountKnown = 1024
}

internal struct RentalTrace
{
    private bool _seen, _previousSeen, _eligibleSeen;
    private uint _lastFrame, _previousFrame, _eligibleFrame, _revision;
    private RentalObservation _last, _previous;

    public void Observe(uint frame, RentalObservation state, uint revision)
    {
        if (_revision != revision) this = default;
        _revision = revision;
        if (_seen && _last != state)
        {
            _previousSeen = true;
            _previous = _last;
            _previousFrame = _lastFrame;
        }
        _seen = true;
        _last = state;
        _lastFrame = frame;
        const RentalObservation required = RentalObservation.Parked | RentalObservation.Rack |
            RentalObservation.Empty | RentalObservation.Paired | RentalObservation.AtHome |
            RentalObservation.Homeward | RentalObservation.HomeTarget;
        const RentalObservation blocked = RentalObservation.ActorInVehicle | RentalObservation.Unstable;
        if ((state & (required | blocked)) == required)
        {
            _eligibleSeen = true;
            _eligibleFrame = frame;
        }
    }

    public string Describe()
    {
        if (!_seen || _revision != CityBikesDiagnostics.RentalTraceRevision) return "last=unobserved";
        return "last=" + _lastFrame + ":" + _last +
            "; previous=" + (_previousSeen ? _previousFrame + ":" + _previous : "unobserved") +
            "; returnEligibleFrame=" + (_eligibleSeen ? _eligibleFrame.ToString() : "none");
    }
}

public partial class BikeshareProbeSystem
{
    private int _withdrawnOffers, _missingRentals, _missingRentalsDetected, _missingOffers, _otherRecoveries;

    private void CountRecovery(string kind)
    {
        switch (kind)
        {
            case "withdrawnOffer": _withdrawnOffers++; break;
            case "activeRental": _missingRentals++; break;
            case "uncollectedOffer": _missingOffers++; break;
            default: _otherRecoveries++; break;
        }
    }

    private void TraceLiveRental(ProviderLease lease, uint frame)
    {
        var state = lease.HomewardObserved ? RentalObservation.Homeward : RentalObservation.None;
        if (EntityManager.HasComponent<ParkedCar>(lease.Bike))
        {
            state |= RentalObservation.Parked;
            if (ValidReturnParking(EntityManager.GetComponentData<ParkedCar>(lease.Bike).m_Lane))
                state |= RentalObservation.Rack;
        }
        if (lease.PlacementPending || EntityManager.HasComponent<FixParkingLocation>(lease.Bike))
            state |= RentalObservation.Unstable;
        if (EntityManager.HasBuffer<Passenger>(lease.Bike))
        {
            state |= RentalObservation.PassengerCountKnown;
            if (EntityManager.GetBuffer<Passenger>(lease.Bike, true).Length == 0)
                state |= RentalObservation.Empty;
        }
        var citizenLive = Live(lease.Citizen);
        if (EntityManager.HasComponent<Game.Vehicles.PersonalCar>(lease.Bike))
        {
            var car = EntityManager.GetComponentData<Game.Vehicles.PersonalCar>(lease.Bike);
            if ((car.m_State & PersonalCarFlags.HomeTarget) != 0) state |= RentalObservation.HomeTarget;
            if (citizenLive && car.m_Keeper == lease.Citizen && EntityManager.HasComponent<BicycleOwner>(lease.Citizen)
                && EntityManager.GetComponentData<BicycleOwner>(lease.Citizen).m_Bicycle == lease.Bike)
                state |= RentalObservation.Paired;
        }
        if (citizenLive && Live(lease.Home) && EntityManager.HasComponent<CurrentBuilding>(lease.Citizen)
            && EntityManager.GetComponentData<CurrentBuilding>(lease.Citizen).m_CurrentBuilding == lease.Home)
            state |= RentalObservation.AtHome;
        var actor = LeaseActor(lease);
        if (actor != Unity.Entities.Entity.Null)
        {
            state |= RentalObservation.ActorKnown;
            if (EntityManager.HasComponent<CurrentVehicle>(actor)) state |= RentalObservation.ActorInVehicle;
        }
        lease.Trace.Observe(frame, state, CityBikesDiagnostics.RentalTraceRevision);
    }
}
