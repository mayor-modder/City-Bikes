namespace Bikeshareprototype;

internal enum InterruptedParking { None, Finish, Search, Garage }

internal static class InterruptedRentalPolicy
{
    internal static InterruptedParking RestoreCheck(string? saved, bool activeRental) =>
        !activeRental ? InterruptedParking.None : saved switch
        {
            nameof(InterruptedParking.Finish) => InterruptedParking.Finish,
            nameof(InterruptedParking.Search) => InterruptedParking.Search,
            nameof(InterruptedParking.Garage) => InterruptedParking.Garage,
            _ => InterruptedParking.None
        };

    // ResidentAI removes the passenger immediately and queues CurrentVehicle
    // removal for the frame barrier. Both live rider flags must confirm the exit.
    internal static bool MayIgnoreVehicleLink(bool exiting, bool inVehicle, bool verifiedActor, int passengers) =>
        exiting && !inVehicle && verifiedActor && passengers == 0;

    // After a failed native rack search, consider the nearest station whose
    // normal walking catchment reaches the search area. Never extend by more
    // than the default 250 m, even on a map configured for long walks.
    internal static float GarageSearchRadius(float parkingRadius, float pickupRadius) =>
        parkingRadius + (pickupRadius > 0f && pickupRadius < float.PositiveInfinity
            ? System.Math.Min(250f, pickupRadius) : 0f);

    // Real garage occupants include dock offers. Count that overlap once.
    // Keep other vehicles' inbound reservations and every physical slot intact.
    internal static int HoldsRequired(int capacity, int parked, int stored, int inbound, int dockOffers)
    {
        if (capacity <= 0 || parked < 0 || stored < 0 || inbound < 0 || dockOffers < 0) return -1;
        var places = (long)capacity - System.Math.Max(parked, dockOffers) - inbound;
        if (places < 1) return -1;
        return (int)System.Math.Max(0L, stored + 1L - places);
    }

    internal static bool UnparkableEndpoint(bool atEnd, bool obsolete, bool hasParkingLane, bool hasGarage) =>
        atEnd && !obsolete && !hasParkingLane && !hasGarage;

    internal static InterruptedParking Parking(bool activeRental, bool paired, bool dismounted,
        int passengers, bool wouldDelete, bool changing, bool reachedSpace, bool legalSpace, bool verifiedPosition)
    {
        if (!activeRental || !paired || !dismounted || passengers != 0 || !wouldDelete || changing)
            return InterruptedParking.None;
        if (reachedSpace && legalSpace) return InterruptedParking.Finish;
        return verifiedPosition ? InterruptedParking.Search : InterruptedParking.None;
    }

    // Indoors, an unspawned bicycle has a useful position only while it is
    // still boarding at a verified local parking connection.
    internal static bool VerifiedIndoorBoarding(bool boarding, bool reached, bool parkingSpace,
        bool connection, bool localGarage, bool nearby) =>
        boarding && reached && parkingSpace && connection && localGarage && nearby;

    // Protect only the ownership link while native removal is in progress.
    // This must never give the vehicle a dock, a return or a new borrower.
    internal static bool CanProtectRiddenBike(bool removing, bool activeRental, bool paired, int passengers,
        bool sameTransport, bool riderMatches, bool safeVehicle) =>
        removing && activeRental && paired && passengers == 1 && sameTransport && riderMatches && safeVehicle;

    internal static bool CanParkAfterRemoval(bool activeRental, bool citizenGone, bool riderGone, int passengers,
        bool custodyMatches, bool keeperMatches, bool safeVehicle) =>
        activeRental && citizenGone && riderGone && passengers == 0 && custodyMatches && keeperMatches && safeVehicle;

    internal static bool CanDetach(bool removing, bool activeRental, bool empty, bool paired,
        bool parkedLegally, bool correcting, bool riderOnBike) =>
        removing && activeRental && empty && paired && parkedLegally && !correcting && !riderOnBike;
}
