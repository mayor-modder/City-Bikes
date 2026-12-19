using System;
using System.Linq;
using Bikeshareprototype;

internal static class CargoRecoveryTests
{
    public static void Run(Action<bool, string> check)
    {
        check(CargoDepotPolicy.PreferDock(1, 400, 0, 100),
            "One open dock beats a closer full station while a recovery path is pending");
        check(!CargoDepotPolicy.PreferDock(0, 100, 1, 400),
            "A nearby full station cannot take priority back from a real opening");
        check(CargoDepotPolicy.PreferDock(3, 500, 1, 100) && CargoDepotPolicy.PreferDock(1, 100, 1, 400),
            "Among open docks prefer the larger drop and then the nearer handoff");
        check(CargoDepotPolicy.PreferDock(0, 100, 0, 400),
            "With no free dock, prefer an opening at the nearest usable station");
        const uint day = 262144;
        foreach (var start in new[] { 0u, 4u, uint.MaxValue - 23 })
        {
            var clock = new RecoveryProgress();
            uint At(uint diff) => unchecked(start + diff);
            check(!clock.ObserveAccess(false, start, day), "An old failure count cannot backdate a lost load");
            check(!clock.ObserveAccess(false, start, day), "Paused time does not age a load");
            check(!clock.ObserveAccess(false, At(day - 1), day), "No retirement before 24 game hours");
            check(clock.ObserveAccess(false, At(day), day), "The exact 24-hour boundary includes frame wrap");
            check(!clock.ObserveAccess(true, At(day), day) && !clock.blocked,
                "Arrival access wins even on the last tick");
            check(!clock.ObserveAccess(false, At(day + 1), day), "New access loss receives a fresh day");
            clock.ClearAccessClock();
            check(!clock.ObserveAccess(false, At(2 * day + 2), day), "Ambiguous custody breaks the outage window");
        }
        var retry = new RecoveryProgress();
        uint last = 0;
        for (int i = 1; i <= RecoveryProgress.FailureLimit; i++)
        {
            uint delay = retry.RecordFailure();
            check(delay > last && retry.Suspended == (i == RecoveryProgress.FailureLimit),
                "Only confirmed failed replacements increase the delay and eventually stop departures");
            last = delay;
        }
        check(!retry.ObserveAccess(true, 900000, day) && retry.Suspended,
            "Valid geometry alone cannot repeatedly restart a failed route");
        retry.ObserveAccess(false, 900001, day);
        check(!retry.ObserveAccess(true, 900002, day) && !retry.Suspended && retry.failures == 0,
            "Restoring lost access permits a fresh route");
        retry.ObserveAccess(false, 901000, day);
        retry.RecordFailure();
        retry.Resume();
        check(retry.blocked && retry.since == 901000 && retry.failures == 0,
            "Manual resume never rewinds the confirmed access outage");
        check(!retry.ObserveAccess(false, 10, day), "A backwards save clock cannot age a load by years");
        check(DistributionPolicy.DeliverySize(7, 0) == 0 && DistributionPolicy.DeliverySize(7, -1) == 0 &&
            DistributionPolicy.DeliverySize(7, 1) == 1 && DistributionPolicy.DeliverySize(2, 10) == 2,
            "Reserve only cargo that fits free native and shared docks");

        var a = new DeliveryReceiverCandidate("a", 2, 50, 20, .5f);
        var b = new DeliveryReceiverCandidate("b", 5, 100, 20, .25f);
        var donor = new DeliveryReceiverCandidate("donor", 10, 2, 1, .9f, true);
        var far = new DeliveryReceiverCandidate("far", 7, 3000, 20, 0);
        var full = new DeliveryReceiverCandidate("full", 0, 1, 1, 1);
        var choice = DeliveryReceiverPolicy.Choose(new[] { a,b,donor,far,full }, "", 7, 0, 1000, 700, true);
        check(choice.Receiver == "b" && choice.Count == 5, "Prefer a larger feasible partial stop");
        choice = DeliveryReceiverPolicy.Choose(new[] { a,b,donor,far,full }, "a", 7, 0, 1000, 700, true);
        check(choice.Receiver == "a" && choice.Count == 2, "An assigned refill can still accept a partial load");
        choice = DeliveryReceiverPolicy.Choose(new[] { a,b,donor,far,full }, "a", 5, 0, 1000, 700, true);
        check(choice.Receiver == "b" && choice.Count == 5, "One feasible whole drop beats an extra trip");
        choice = DeliveryReceiverPolicy.Choose(new[] { donor,far,full }, "", 7, 0, 1000, 700, true);
        check(choice.Receiver == null, "A small drop cannot bypass donor, capacity or travel guards");
        var book = new ProviderFleetBook();
        var source = book.Open("source", 9);
        var first = book.Restore("first", "first-id", new ProviderInventorySnapshot { Capacity = 3, Balance = -3 });
        var second = book.Restore("second", "second-id", new ProviderInventorySnapshot { Capacity = 6, Balance = -6 });
        var cargo = Enumerable.Range(0, 7).Select(i => {
            if (!book.TryReserveStoredCargo(source, "cargo-" + i, out var token)) throw new Exception();
            return Tuple.Create(source, token);
        }).ToArray();
        check(first.Inventory.TryReserveInbound("other", 1) && first.Inventory.TryReserveInbound("tour", 2) &&
            book.CanDeliverBatch(cargo.Take(2).ToArray(),first,"tour") && !book.CanDeliverBatch(cargo,first,"tour"),
            "Two available docks cap the first stop");
        foreach (var item in cargo.Take(2)) check(book.Deliver(source,item.Item2,first,"tour"),"First stop transfers once");
        check(!book.Deliver(source,cargo[2].Item2,first,"tour") && first.Inventory.InboundFor("other")==1 &&
            first.Inventory.Stored==2 && source.Inventory.Cargo==5, "Other reservations and the remainder survive");
        var restored = new ProviderFleetBook();
        var src = restored.Restore(source.Source, source.Epoch, source.Inventory.Snapshot());
        var dest = restored.Restore(second.Source, second.Epoch, second.Inventory.Snapshot());
        check(dest.Inventory.TryReserveInbound("tour",5) && !restored.Deliver(src,cargo[0].Item2,dest,"tour"),
            "An already delivered token cannot be replayed after a save");
        foreach(var item in cargo.Skip(2)) check(restored.Deliver(src,item.Item2,dest,"tour"),"Second stop commits remaining credit");
        check(src.Inventory.Cargo==0 && src.Inventory.Stored==2 && dest.Inventory.Stored==5 &&
            first.Inventory.Stored + dest.Inventory.Stored + src.Inventory.Stored==9, "Split delivery conserves the network");
        check(restored.TryReserveStoredForCollection(src,"held",out var held) && !restored.RetireCargo(src,held),
            "An unconfirmed load cannot be retired");
        check(restored.TryReserveStoredCargo(src,"lost",out var lost) && !restored.RetireCargo(dest,lost) &&
            restored.RetireCargo(src,lost) && !restored.RetireCargo(src,lost),
            "Only the actual owner can retire a confirmed lost token, exactly once");
        var saved=ProviderInventory.Restore(src.Inventory.Snapshot());
        check(saved.FleetSize==1 && saved.Cargo==0 && saved.Stored==0 && saved.Held==1 && dest.Inventory.Stored==5,
            "Timeout subtracts one asset without refund or replacement");
    }
}
