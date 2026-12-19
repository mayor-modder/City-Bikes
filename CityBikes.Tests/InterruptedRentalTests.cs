using System;
using Bikeshareprototype;

internal static class InterruptedRentalTests
{
    public static void Run(Action<bool, string> check)
    {
        foreach (var stage in new[] { InterruptedParking.Finish, InterruptedParking.Search, InterruptedParking.Garage })
            check(InterruptedRentalPolicy.RestoreCheck(stage.ToString(), true) == stage &&
                InterruptedRentalPolicy.RestoreCheck(stage.ToString(), false) == InterruptedParking.None,
                "Only active loans may resume their saved parking check");
        foreach (var unknown in new string?[] { null, "", "2", "search", "Other", "Finish, Search" })
            check(InterruptedRentalPolicy.RestoreCheck(unknown, true) == InterruptedParking.None,
                "Missing and unknown parking stages do not start a repair");
        check(InterruptedRentalPolicy.GarageSearchRadius(150f, 250f) == 400f &&
            InterruptedRentalPolicy.GarageSearchRadius(80f, 100f) == 180f,
            "A failed surface search can also reach the nearest station serving its edge");
        check(InterruptedRentalPolicy.GarageSearchRadius(150f, 1000f) == 400f &&
            InterruptedRentalPolicy.GarageSearchRadius(150f, float.PositiveInfinity) == 150f &&
            InterruptedRentalPolicy.GarageSearchRadius(150f, float.NaN) == 150f &&
            InterruptedRentalPolicy.GarageSearchRadius(150f, -1f) == 150f,
            "Oversize or invalid catchments cannot cause a citywide parking search");
        check(InterruptedRentalPolicy.MayIgnoreVehicleLink(true, false, true, 0),
            "A deferred exit reference with an empty passenger buffer is not a rider");
        check(!InterruptedRentalPolicy.MayIgnoreVehicleLink(true, true, true, 0) &&
            !InterruptedRentalPolicy.MayIgnoreVehicleLink(false, false, true, 0) &&
            !InterruptedRentalPolicy.MayIgnoreVehicleLink(true, false, false, 0) &&
            !InterruptedRentalPolicy.MayIgnoreVehicleLink(true, false, true, 1),
            "A current rider, unverified exit or pending passenger keeps the vehicle");
        check(InterruptedRentalPolicy.HoldsRequired(400, 21, 379, 0, 0) == 1,
            "An empty physical spot displaces a stored credit when the shared account is full");
        check(InterruptedRentalPolicy.HoldsRequired(400, 22, 379, 0, 0) == 2,
            "Existing physical overflow is covered before one more vehicle parks");
        check(InterruptedRentalPolicy.HoldsRequired(20, 18, 1, 2, 0) == -1,
            "Never consume places promised to arriving vans");
        check(InterruptedRentalPolicy.HoldsRequired(20, 18, 1, 0, 19) == 1,
            "An outstanding offer's dock remains protected");
        check(InterruptedRentalPolicy.HoldsRequired(20, 20, 0, 0, 0) == -1,
            "Never add another vehicle to a physically full garage");
        check(InterruptedRentalPolicy.HoldsRequired(20, 4, 5, 3, 0) == 0,
            "No need to set stock aside when free space exists");
        var book = new ProviderFleetBook();
        var station = book.Open("station", 20);
        check(book.TryReserveStoredForCollection(station, "local-space", out var local) &&
            station.Inventory.Stored == 19 && station.Inventory.Held == 1 &&
            station.Inventory.Cargo == 0 && station.Inventory.FleetSize == 20,
            "A parking hold can only take one real stored credit, never van cargo");
        var saved = station.Inventory.Snapshot();
        var resumed = new ProviderFleetBook();
        var reopened = resumed.Restore("station", station.Epoch, saved);
        check(reopened.Inventory.State(local) == 4 && reopened.Inventory.Stored == 19 &&
            resumed.Release(reopened, local) && !resumed.Release(reopened, local) &&
            reopened.Inventory.Stored == 20 && reopened.Inventory.Held == 0 && reopened.Inventory.FleetSize == 20,
            "Only the originating station gets its single credit back after a parking hold and reload");
        for (var bits = 0; bits < 16; bits++)
        {
            var endpoint = InterruptedRentalPolicy.UnparkableEndpoint((bits & 1) != 0, (bits & 2) != 0,
                (bits & 4) != 0, (bits & 8) != 0);
            check(endpoint == (bits == 1), "Only a final, current endpoint without either kind of space qualifies");
        }
        for (var mask = 0; mask < 512; mask++)
        {
            var active = (mask & 1) != 0;
            var paired = (mask & 2) != 0;
            var dismounted = (mask & 4) != 0;
            var failed = (mask & 8) != 0;
            var unsafeChange = (mask & 16) != 0;
            var reached = (mask & 32) != 0;
            var legal = (mask & 64) != 0;
            var visible = (mask & 128) != 0;
            var passengers = (mask & 256) != 0 ? 0 : 1;
            var result = InterruptedRentalPolicy.Parking(active, paired, dismounted, passengers, failed,
                unsafeChange, reached, legal, visible);
            if (!active || !paired || !dismounted || !failed || unsafeChange || passengers != 0)
                check(result == InterruptedParking.None, "Never take over an occupied, unrelated, pending or healthy trip");
            else if (reached && legal)
                check(result == InterruptedParking.Finish, "Let the game park at the verified lane");
            else if (visible)
                check(result == InterruptedParking.Search, "Use native parking repair only from the actual dismount");
            else
                check(result == InterruptedParking.None, "No roadside fix from an unspawned vehicle");
        }
        check(InterruptedRentalPolicy.Parking(true, true, true, -1, true, false, true, true, true) ==
            InterruptedParking.None, "Missing passenger information is unsafe");
        for (var mask = 0; mask < 64; mask++)
        {
            bool On(int fact) => (mask & fact) != 0;
            check(InterruptedRentalPolicy.VerifiedIndoorBoarding(On(1), On(2), On(4), On(8), On(16), On(32)) ==
                (mask == 63), "An indoor departure needs boarding at a reached parking connection, a legal local garage and a nearby position");
        }
        for (var mask = 0; mask < 64; mask++)
        {
            bool Has(int flag) => (mask & flag) != 0;
            foreach (var passengers in new[] { -1, 0, 1, 2 })
            {
                check(InterruptedRentalPolicy.CanProtectRiddenBike(Has(1), Has(2), Has(4), passengers, Has(8),
                    Has(16), Has(32)) == (mask == 63 && passengers == 1),
                    "Protect only an exact single-rider match during confirmed removal, without moving the vehicle");
                check(InterruptedRentalPolicy.CanParkAfterRemoval(Has(1), Has(2), Has(4), passengers,
                    Has(8), Has(16), Has(32)) == (mask == 63 && passengers == 0),
                    "No parking until both rider entities have left, custody is intact and the bicycle is empty");
            }
        }
        check(!InterruptedRentalPolicy.CanDetach(true, true, true, false, true, false, false),
            "Do not take an unrelated bicycle on departure");
        check(!InterruptedRentalPolicy.CanDetach(true, true, true, true, false, false, false),
            "No departure handoff without legal parking");
        check(!InterruptedRentalPolicy.CanDetach(false, true, true, true, true, false, false),
            "Moving away is not proof the borrower was removed");
        check(!InterruptedRentalPolicy.CanDetach(true, true, true, true, true, true, false),
            "Never detach a borrower while parking is pending");
        check(!InterruptedRentalPolicy.CanDetach(true, true, true, true, true, false, true),
            "Do not detach a rider still inside the vehicle");
        check(InterruptedRentalPolicy.CanDetach(true, true, true, true, true, false, false),
            "A removed borrower may leave an empty legal rental behind");
    }
}
