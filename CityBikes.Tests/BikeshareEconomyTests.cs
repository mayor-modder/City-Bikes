using System;
using Bikeshareprototype;

internal static class BikeshareEconomyTests
{
    public static void Run(Action<bool, string> check)
    {
        var month = BikeshareEconomy.UnitsPerMonth;
        var economy = new BikeshareEconomy();
        check(economy.Fare == 2 && economy.Open.Month == -1 && !economy.LastComplete.HasValue,
            "New cities use the starting fare and have no completed month");
        check(BikeshareEconomy.Restore(economy.Snapshot()).Open.Month == -1,
            "An unstarted city survives save and reload");

        var start = 24L * month;
        check(economy.Advance(start, 100, 200) == 0, "There is no back billing at initialization");
        economy.RecordPickup(2);
        economy.Fare = 3;
        economy.RecordPickup(2);
        economy.RecordPickup(0);
        economy.RecordPickup(0);
        check(economy.Open.Rides == 4 && economy.Open.Revenue == 4,
            "The amount received controls revenue and free or unpaid pickups still count");

        var maintenance = economy.Advance(start + month / 2, 30, 40);
        check(maintenance == 100 && economy.Open.StationUpkeep == 100,
            "Elapsed maintenance uses the previous fleet and building upkeep samples");
        check(economy.Advance(start + month / 2, 20, 20) == 0,
            "Changing live fleet inputs at the same tick does not charge twice");
        check(economy.Advance(start + month / 4, 1, 1) == 0 && economy.Open.Month == 24,
            "Stale time cannot rewind period accounting");
        check(economy.Advance(start + month, 20, 20) == 20,
            "Only surviving fleet units accrue after the midpoint");
        var full = economy.LastComplete.GetValueOrDefault();
        check(full.Month == 24 && full.Rides == 4 && full.Revenue == 4 &&
            full.FleetMaintenance == 120 && full.StationUpkeep == 110 &&
            full.Net == -226 && full.SuggestedFare == 58,
            "Complete period separates costs and rounds the operating break-even fare upward");
        check(economy.Open.Month == 25 && economy.Open.Rides == 0 && economy.Fare == 3,
            "Rollover resets the open period without changing the mayor's fare");
        economy.RecordPickup(3);
        check(economy.Open.Rides == 1 && economy.Open.Revenue == 3,
            "A new borrower in the next period is independently reported");

        var migrated = new BikeshareEconomy { Fare = 0 };
        check(migrated.Advance(start + month / 4, 1, 3) == 0,
            "Accrual on old saves starts at migration");
        migrated.RecordPickup(0);
        check(migrated.Advance(start + month / 2, 1, 3) == 0 && migrated.Open.OperatingCosts == 0,
            "Sub-unit fleet and native upkeep costs accrue without rounding each sample");
        migrated = BikeshareEconomy.Restore(migrated.Snapshot());
        check(migrated.Fare == 0 && migrated.Open.Rides == 1,
            "Save and reload preserve a free service and its pickups");
        check(migrated.Advance(start + 3 * month / 4, 1, 3) == 1 && migrated.Open.StationUpkeep == 1,
            "Save and reload preserve both fractional cost carries");
        check(migrated.Advance(start + month, 1, 3) == 0 &&
            !migrated.LastComplete.HasValue && migrated.Open.Month == 25,
            "A partial migration period cannot enter the break-even calculation");
        check(migrated.Advance(start + month + month / 4, 1, 3) == 1,
            "Unbilled maintenance carries across the month boundary");
        check(migrated.Advance(start + 3 * month, 1, 3) == 3,
            "An update spanning two boundaries posts each elapsed unit exactly once");
        check(migrated.LastComplete is BikeshareEconomyMonth quiet && quiet.Month == 26 &&
            quiet.Rides == 0 && quiet.OperatingCosts == 5 && !quiet.SuggestedFare.HasValue,
            "A completed month with zero riders has no break-even estimate");
        migrated = BikeshareEconomy.Restore(migrated.Snapshot());
        check(migrated.Advance(start + 3 * month, 1, 3) == 0 &&
            migrated.LastComplete.GetValueOrDefault().Month == 26,
            "Reload at the posting boundary cannot duplicate a charge");

        var invalid = migrated.Snapshot();
        invalid.FleetRemainder = month;
        bool rejected = false;
        try { BikeshareEconomy.Restore(invalid); }
        catch (ArgumentException) { rejected = true; }
        check(rejected, "Invalid persisted fractional state is rejected");
    }
}
