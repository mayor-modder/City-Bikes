using System;
using System.Numerics;
using Bikeshareprototype;

internal static class SidewalkStockTests
{
    internal static void Run(Action<bool,string> check)
    {
        const int capacity = 5;
        var small = SidewalkLayout.Find("BikesharePrototype_Sidewalk05")!;
        check(small.Count == capacity, "Five storage positions");
        CheckRow(check, small, 5, 8, 1);
        check(small.PolesAfter[0] == 0, "The five-space light mounts on the kiosk, before the first dock");
        check(SidewalkLayout.All[1].PolesAfter[0] == 8 && SidewalkLayout.All[2].PolesAfter[0] == 8 &&
            SidewalkLayout.All[2].PolesAfter[1] == 22, "Long rows retain their separate poles");
        CheckRow(check, SidewalkLayout.Find("BikesharePrototype_Sidewalk15")!, 15, 21, 1);
        CheckRow(check, SidewalkLayout.Find("BikesharePrototype_Sidewalk30")!, 30, 40, 2);
        check(SidewalkLayout.Find("BicycleStop02") == null && SidewalkLayout.Find("BikesharePrototype_Sidewalk50") == null,
            "Only registered dock sizes qualify");
        var book = new ProviderFleetBook();
        var fleet = book.Open("sidewalk", capacity);
        check(book.TryReserve(fleet, "first", out var id), "First offer uses one stored vehicle");
        check(book.MarkIdle(fleet, id) && !book.HasBorrower("first"), "A declined offer frees the rider");
        book = new ProviderFleetBook();
        fleet = book.Restore(fleet.Source, fleet.Epoch, fleet.Inventory.Snapshot());
        var stock = fleet.Inventory;
        for (var i = 0; i < 10; i++)
        {
            check(stock.Stored == 4 && stock.Idle == 1 && stock.FleetSize == capacity,
                "A docked bike survives repeated declines without a second credit");
            check(DistributionPolicy.ReceivingSlots(stock.FreeDeliverySlots, capacity, 1, 0, stock.Stored) == 0,
                "The parked bike blocks a delivery to its dock");
            check(book.TryReserveIdle(fleet, id, "rider", out var next), "The same bike can be offered in place");
            check(!book.TryReserveIdle(fleet, id, "other", out _), "The previous loan cannot be offered twice");
            id = next;
            check(book.MarkIdle(fleet, id) && !book.HasBorrower("rider"), "Repeat decline keeps the bike at the dock");
        }
        check(book.TryReserveIdle(fleet, id, "next", out var pickup) && stock.MarkRented(pickup),
            "A new rider can pick up the declined vehicle");
        check(DistributionPolicy.ReceivingSlots(stock.FreeDeliverySlots, capacity, 0, 0, stock.Stored) == 1,
            "Physical departure frees exactly one dock");
        check(small.SlotAt(0) == 4 && small.SlotAt(1) == 0, "Parking lane endpoints");
        check(small.BlockedSlots(0, 51) == 16, "A blocked first bay leaves its neighbour clear");
        check(small.BlockedSlots(50, 52) == 24, "An overlap across two bays prevents both placements");
        check(small.BlockedSlots(204, 255) == 1, "An obstruction nearest the kiosk blocks that bay");
        check(small.BlockedSlots(0, 255) == 31, "All five bays can be blocked");
        for (int i = 0; i < capacity; i++)
            check(small.SlotAt((i + .5f) / capacity) == capacity - 1 - i,
                "Lane and display slot order");
        for (int occupied = 0; occupied < 1 << capacity; occupied++)
        {
            var room = capacity - BitOperations.PopCount((uint)occupied);
            for (int stored = -1; stored <= capacity + 1; stored++)
            {
                var slots = small.Vacancies(stored, occupied);
                check((slots & occupied) == 0, "No overlap with native parked bikes");
                check((slots >> capacity) == 0, "Only use slots within the rack");
                check(BitOperations.PopCount((uint)slots) == Math.Clamp(stored, 0, room),
                    "Do not assign more vehicles than the rack can hold");
            }
        }
        var origin = book.Open("home-dock", capacity);
        var ids = new string[capacity];
        for (int i = 0; i < capacity; i++)
        {
            check(small.SlotAt(small.CurvePosition(i)) == i, "Correct native slot");
            check(book.TryDockStored(origin, out ids[i]) && origin.Inventory.Stored == capacity - i - 1 &&
                origin.Inventory.Idle == i + 1 && origin.Inventory.Offered == 0, "Docking a real vehicle spends exactly one credit");
        }
        check(!book.TryDockStored(origin, out _), "Cannot dock a sixth vehicle");
        var snapshot = origin.Inventory.Snapshot();
        book = new ProviderFleetBook();
        origin = book.Restore(origin.Source, origin.Epoch, snapshot);
        check(!book.TryDockStored(origin, out _) && origin.Inventory.Available == capacity, "No second fleet on reload");
        check(book.TryReserveIdle(origin, ids[0], "rider A", out var loan) && origin.Inventory.MarkRented(loan), "Borrow from the dock");
        check(book.MarkIdle(origin, loan) && book.TryReserveIdle(origin, loan, "rider B", out var again) &&
            origin.Inventory.MarkRented(again), "The returned vehicle can be borrowed in place");
        check(!book.TryReserveIdle(origin, loan, "rider C", out _) && origin.Inventory.FleetSize == capacity &&
            origin.Inventory.Idle == 4 && origin.Inventory.Rented == 1, "Reusing a vehicle never duplicates it");
    }

    private static void CheckRow(Action<bool, string> check, SidewalkLayout row, int capacity, int length, int poles)
    {
        check(row.Count == capacity && row.Length == length && row.PolesAfter.Length == poles, "Dock dimensions");
        check(row.Accepts(capacity, 1) && !row.Accepts(capacity - 1, 1) && !row.Accepts(capacity, 2),
            "Require a complete lane of the correct size before opening a fleet");
        check(row.KioskX - .387f > -length / 2f && row.SlotX(0) - .91f > row.KioskX + .387f &&
            row.SlotX(capacity - 1) + .73f < length / 2f, "The kiosk and vehicles fit inside the frontage");
        foreach (var pole in row.PolesAfter)
        {
            if (pole == 0)
            {
                check(capacity == 5 && poles == 1, "Only the small row mounts its light on the kiosk");
                continue;
            }
            check(pole > 0 && pole < capacity, "Freestanding poles sit between docks");
            var gap = row.SlotX(pole) - row.SlotX(pole - 1);
            var lateral = gap * Math.Sin(Math.PI * SidewalkLayout.Angle / 180) / 2;
            check(lateral > .328 + .029, "The post clears the handlebars on both sides");
        }
        int all = (1 << capacity) - 1;
        check(row.BlockedSlots(0, 255) == all && row.Vacancies(capacity + 1, 0) == all,
            "Full overlap and vacancy masks span the entire row");
        var book = new ProviderFleetBook();
        var fleet = book.Open(row.Name, capacity);
        int scooters = 0;
        for (int i = 0; i < capacity; i++)
        {
            int bit = 1 << i;
            int center = (int)(row.CurvePosition(i) * 255);
            check(row.SlotAt(row.CurvePosition(i)) == i && row.BlockedSlots(center, center + 1) == bit,
                "Native parking and overlap masks agree at every position");
            check(row.Vacancies(2, all ^ bit) == bit && row.Vacancies(1, bit - 1) == bit,
                "A single available space is usable, including the far end");
            check(book.TryDockStored(fleet, out _) && fleet.Inventory.Stored == capacity - 1 - i,
                "Each new docked vehicle uses a fleet credit");
            if (SidewalkLayout.Scooter(i)) scooters++;
        }
        check(scooters == capacity / 5, "A consistent mix of bikes and scooters");
        var saved = fleet.Inventory.Snapshot();
        book = new ProviderFleetBook();
        var restored = book.Restore(fleet.Source, fleet.Epoch, saved);
        check(restored.Inventory.Idle == capacity && !book.TryDockStored(restored, out _),
            "Reload preserves the occupied docks and cannot duplicate the fleet");
    }
}
