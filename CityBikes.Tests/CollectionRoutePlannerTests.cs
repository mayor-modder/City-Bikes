using System;
using System.Collections.Generic;
using System.Linq;
using Bikeshareprototype;
internal static class CollectionRoutePlannerTests
{
    public static void Run(Action<bool,string> check)
    {
        var depot=new CollectionStop(-1,0,0,0);
        // All three nearby buildings have no surplus. A stocked fourth station
        // can still send a direct truck, with the closest full load ranked first.
        int[] stocks = { 0, 0, 0, 24, 107, 18 };
        var urgentSources = DistributionPolicy.DispatchSources(stocks, n => Math.Min(n, 20)).ToArray();
        check(urgentSources.SequenceEqual(new[] { (24, true), (107, true), (18, true), (0, false), (0, false), (0, false) }),
            "Compare up to three donors without adding more rack searches");
        check(DistributionPolicy.DispatchSources(stocks, n => n).First() == (107, true),
            "A large hub can reach surplus beyond the closest depleted stations");
        check(DistributionPolicy.DispatchSources(stocks, null).SequenceEqual(stocks.Take(3).Select(n => (n, false))),
            "Ordinary service still searches just the nearby collection routes");
        check(DistributionPolicy.DispatchSources(new[] { 0, 3 }, n => n).First() == (3, true),
            "Small donors still help when a larger refill is unavailable");
        var mixed = DistributionPolicy.DispatchSources(new[] { 0, 6, 24, 107 }, n => n)
            .Where(dispatch => dispatch.Direct).Select(dispatch => dispatch.Source);
        check(mixed.SequenceEqual(new[] { 107, 6, 24 }),
            "Check the closest surplus when the two largest loads are across town");
        int[] options = { 6, 7, 9, 11, 90 };
        var alternatives = Enumerable.Range(0, 3).Select(attempt =>
            DistributionPolicy.DispatchSources(options, n => n, (uint)attempt)
                .Where(x => x.Direct).Select(x => x.Source).ToArray()).ToArray();
        check(alternatives.All(a => a.Length == 3 && a[0] == 90 && a[1] == 6)
            && alternatives.Select(a => a[2]).SequenceEqual(new[] { 7, 9, 11 }),
            "A bad road to the first two donors cannot suppress every other surplus");
        check(DistributionPolicy.RefillBudget(5000, 120, 0) == 5000 &&
            DistributionPolicy.RefillBudget(5000, 7, 4096) == 5000 &&
            DistributionPolicy.RefillBudget(5000, 8, 4096) == 12000 &&
            DistributionPolicy.RefillBudget(14000, 16, 4096) == 14000,
            "Only substantial direct refills can travel farther after a local search");
        check(DistributionPolicy.LowForTruck(false, 0, 119, 400, 30) &&
            !DistributionPolicy.LowForTruck(false, 0, 120, 400, 30) &&
            !DistributionPolicy.LowForTruck(false, 1, 0, 400, 30) &&
            !DistributionPolicy.LowForTruck(true, 0, 0, 400, 30),
            "Daytime trucks can head out before a hub runs dry, without duplicating an inbound load");
        check(DistributionPolicy.RefillBudget(5000, 0, 0, true) == 12000 &&
            DistributionPolicy.RefillBudget(5000, 0, 0, false) == 5000 &&
            DistributionPolicy.RefillBudget(15000, 0, 0, true) == 15000,
            "Only the truck search can extend collection range before a station empties, preserving larger limits");
        check(DistributionPolicy.EnoughForDistance(10500, 5000, 80, 17) &&
            !DistributionPolicy.EnoughForDistance(10500, 5000, 80, 16) &&
            !DistributionPolicy.EnoughForDistance(10500, 5000, 15, 7) &&
            DistributionPolicy.EnoughForDistance(10500, 5000, 15, 8) &&
            DistributionPolicy.EnoughForDistance(5000, 5000, 80, 1),
            "A reservation that shrinks below the long-trip minimum cannot send a small load across town");
        check(DistributionPolicy.CanExtendRefill(8, 3) && !DistributionPolicy.CanExtendRefill(8, 4)
            && DistributionPolicy.CanExtendRefill(1, 0) && !DistributionPolicy.CanExtendRefill(1, 1),
            "Long trips leave room for local service, including on a single-collector network");
        int Reserve(int spaces, int low, bool night, uint wait) =>
            DistributionPolicy.DonorReserve(spaces, night, low, 60, 80, wait);
        check(Reserve(20, 20, false, 4095) == 12 && Reserve(20, 20, false, 4096) == 8,
            "A local station at target can share four after a sustained shortage");
        check(Reserve(270, 20, false, 4096) == 108 && Reserve(400, 30, false, 4096) == 180,
            "An emergency donor retains a buffer above its own refill trigger");
        check(Reserve(20, 20, true, 4096) == 16 && Reserve(16, 20, false, 4096) == 7 &&
            DistributionPolicy.DonorReserve(16, false, 0, 10, 80, uint.MaxValue) == 1,
            "Round up protected stock, keep at least one and preserve overnight targets");
        CollectionPlan BulkRack(int stock, int returnMetres, bool truck) =>
            CollectionRoutePlanner.Plan(new[] { new CollectionStop(0, 100, 0, stock) },
                depot, new CollectionStop(-2, 0, 0, 0), truck ? 120 : 16, 1, false,
                (a, b) => b == 0 ? 5000 : a == 0 ? returnMetres : 0,
                DistributionPolicy.RefillBudget(2500, 0, 0, truck), fullLoad: 16, depot: depot.Id,
                dispatchTruck: truck);
        check(BulkRack(80, 5500, true).Bikes == 80 && BulkRack(17, 7000, true).Bikes == 17 &&
            BulkRack(17, 7001, true).Bikes == 0 && BulkRack(16, 5500, true).Bikes == 0 &&
            BulkRack(16, 5500, false).Bikes == 0,
            "A distant rack needs a truck-sized load and a verified round trip within range");

        var directReceiver = new CollectionStop(-2, 900, 0, 0);
        var directStock = new[] { new CollectionStop(0, 0, 0, 24) };
        CollectionPlan StockTrip(float back) => CollectionRoutePlanner.Plan(directStock, depot, directReceiver, 20, 1, false,
            (a,b) => a == -2 ? back : b == -2 ? 1000 : 0, 2500, fullLoad: 16, depot: depot.Id,
            dispatchTruck: true, preferVerifiedPartial: true);
        check(StockTrip(1500).Bikes == 20 && StockTrip(1501).Bikes == 0 && StockTrip(float.PositiveInfinity).Bikes == 0 &&
            StockTrip(float.NaN).Pending, "Direct stock still requires a confirmed round trip within budget");

        // A rack and a donor can share a lane already pinned by a third vehicle.
        // Recheck it on every poll, including the planner's remembered best route.
        var curbStops = new[] {new CollectionStop(1,1,0,8), new CollectionStop(2,2,0,7), new CollectionStop(3,3,0,1)};
        var curbWindow = new CollectionSeedSearch();
        bool busy = false, alternateBusy = false, pricedBlocked = false;
        bool Available(int stop) => stop == 3 ? !alternateBusy : !busy;
        float CurbCost(int a,int b)
        {
            if ((a > 0 && !Available(a)) || (b > 0 && !Available(b))) pricedBlocked = true;
            return 10;
        }
        CollectionPlan CurbPoll(uint frame) => CollectionRoutePlanner.Plan(curbStops,depot,depot,8,1,false,CurbCost,
            seedWindow:curbWindow,frame:frame,preferVerifiedPartial:true,pickupAvailable:Available);
        check(CurbPoll(0).Bikes == 8,"An open lane permits the full pickup");
        busy = true;
        var alternate = CurbPoll(512);
        check(alternate.Bikes == 1 && alternate.Stops.SequenceEqual(new[]{3}) && !pricedBlocked,
            "A new lane reservation blocks both cached pickups before costing, leaving a legal partial");
        alternateBusy = true;
        check(CurbPoll(1024).Bikes == 0 && !pricedBlocked,"No pickup dispatches when every lane is in use");
        busy = false;
        check(CurbPoll(1536).Bikes == 8,"A freed lane is eligible again without rebuilding the draft");

        CollectionPlan UrgentLoad(int stock, bool truck) => CollectionRoutePlanner.Plan(
            new[]{new CollectionStop(1, 10, 0, stock)}, depot, depot, truck ? 60 : 8, 1, false,
            (_, _) => 10, fullLoad: 8, dispatchTruck: truck, preferVerifiedPartial: true);
        var bulk = UrgentLoad(60, true);
        check(bulk.Bikes == 60 && !bulk.NeedsVanRoute(8),
            "An empty hub accepts a verified daytime truckload from one donor");
        check(UrgentLoad(8, true).NeedsVanRoute(8) && UrgentLoad(1, false).Bikes == 1,
            "An urgent van-sized pickup can leave with even one confirmed vehicle");

        var seeds=Enumerable.Range(1,7).Select(i=>new CollectionStop(i,i,0,8)).ToArray();
        var window=new CollectionSeedSearch();
        float AcrossRiver(int a,int b)=>(a>0&&a<7)||(b>0&&b<7)?float.PositiveInfinity:10;
        var first=CollectionRoutePlanner.Plan(seeds,depot,depot,8,1,false,AcrossRiver,seedWindow:window);
        check(first.Pending&&first.Bikes==0,"A rejected seed batch yields for the next polling pass");
        var next=CollectionRoutePlanner.Plan(seeds,depot,depot,8,1,false,AcrossRiver,seedWindow:window,frame:512);
        check(!next.Pending&&next.Bikes==8&&next.Anchor==7,"A reachable seventh rack can start a full collection round");
        var partials=Enumerable.Range(1,6).Select(i=>new CollectionStop(i,i,0,4)).Append(new CollectionStop(7,50,0,8)).ToArray();
        var search=new CollectionSeedSearch();
        CollectionPlan Poll(CollectionStop[] supply,uint frame)=>CollectionRoutePlanner.Plan(supply,depot,depot,8,1,false,
            (a,b)=>10,minimumBatch:4,seedWindow:search,frame:frame);
        var provisional=Poll(partials,0);
        check(provisional.Bikes==4 && provisional.Pending && DistributionPolicy.CanDispatch(4,8,0,0),
            "Even a zero-wait partial cannot dispatch while a later seed page remains");
        var final=Poll(partials,512);
        check(!final.Pending&&final.Bikes==8,"Dispatch the full load found on the next page");
        search=new CollectionSeedSearch();
        var smaller=partials.Select(s=>new CollectionStop(s.Id,s.X,0,s.Id==1?6:4)).ToArray();
        check(Poll(smaller,0).Pending,"A partial is provisional until the full-load search finishes");
        var bestPartial=Poll(smaller,512);
        check(!bestPartial.Pending&&bestPartial.Bikes==6,"Release the revalidated best partial once the last page is exhausted");
        check(Poll(smaller.Skip(1).ToArray(),1024).Bikes==4,"A remembered partial pickup cannot use bikes that have left the rack");
        search = new CollectionSeedSearch();
        var changing = Enumerable.Range(1, 5).Select(i => new CollectionStop(i, i, 0, 4))
            .Append(new CollectionStop(6, 22, 0, 8))
            .Append(new CollectionStop(7, 50, 0, 4)).ToArray();
        var firstChangingPage = Poll(changing, 0);
        check(firstChangingPage.Pending && firstChangingPage.Bikes == 4,
            "The full rack is outside the first page of seed estimates");
        var afterRental = Poll(changing.Where(stop => stop.Id != 5).ToArray(), 512);
        check(!afterRental.Pending && afterRental.Bikes == 8 && afterRental.Anchor == 6,
            "An early rack emptying cannot move the first untested full rack behind the seed cursor");
        var many=Enumerable.Range(1,48).Select(i=>new CollectionStop(i,i,0,8)).ToArray();
        var truckSearch=new CollectionSeedSearch();
        var vanSearch=new CollectionSeedSearch();
        CollectionPlan? vanPlan=null;
        for(uint frame=0;frame<8192;frame+=512)
        {
            var truck=CollectionRoutePlanner.Plan(many,depot,depot,90,32,false,(a,b)=>a==b?0:float.PositiveInfinity,
                fullLoad:8,seedWindow:truckSearch,frame:frame);
            if(truck.NeedsVanRoute(8))
                vanPlan=CollectionRoutePlanner.Plan(many,depot,depot,8,1,false,(a,b)=>
                    (a>0&&a!=7)||(b>0&&b!=7)?float.PositiveInfinity:10,seedWindow:vanSearch,frame:frame);
            if(vanPlan?.Bikes==8)break;
        }
        check(vanPlan?.Anchor==7&&vanPlan.Bikes==8,"Van-only seventh rack can dispatch before a 48-rack truck search draft expires");
        var truckClusters = Enumerable.Range(1, 5).Select(i => new CollectionStop(i, i, 0, i <= 3 ? 2 : 1))
            .Concat(Enumerable.Range(6, 5).Select(i => new CollectionStop(i, 1000 + i, 0, i < 10 ? 2 : 1)))
            .ToArray();
        float ClusterRoad(int a, int b) => Math.Abs(
            (a < 0 ? 0 : truckClusters[a - 1].X) - (b < 0 ? 0 : truckClusters[b - 1].X));
        truckSearch = new CollectionSeedSearch();
        CollectionPlan PollTruck(uint frame) => CollectionRoutePlanner.Plan(truckClusters, depot, depot,
            90, 32, false, ClusterRoad, minimumBatch: 4, fullLoad: 8, locality: 750,
            seedWindow: truckSearch, frame: frame, dispatchTruck: true);
        var firstTruckPage = PollTruck(0);
        var secondTruckPage = PollTruck(512);
        check(firstTruckPage.Pending && firstTruckPage.NeedsVanRoute(8),
            "A van-sized truck route leaves the truck search pending and allows independent van route checks");
        check(!secondTruckPage.Pending && secondTruckPage.Bikes == 9 && secondTruckPage.Stops.All(id => id >= 6),
            "A later seed page can dispatch a truck even when an earlier page offers exactly a van load");
        var oneStopVan = CollectionRoutePlanner.Plan(truckClusters, depot, depot, 8, 1, false, ClusterRoad, minimumBatch: 4);
        check(oneStopVan.Bikes == 0, "The van stop limit prevents dispatching the truck route as a van");
        var receiver = new CollectionStop(-2, 100, 0, 0);
        var withOptionalRack = new[] { new CollectionStop(1, 40, 0, 9), new CollectionStop(2, 55, 0, 1) };
        float RoadWithPendingRack(int a, int b) => a == 2 || b == 2 ? float.NaN : a == b ? 0 : 50;
        var verifiedTruck = CollectionRoutePlanner.Plan(withOptionalRack, depot, receiver, 90, 32, false,
            RoadWithPendingRack, fullLoad: 8, depot: depot.Id, seedWindow: new CollectionSeedSearch(), dispatchTruck: true);
        check(!verifiedTruck.Pending && verifiedTruck.Bikes == 9 && verifiedTruck.Stops.SequenceEqual(new[] { 1 }) &&
            verifiedTruck.Distance == 150, "An unresolved optional rack cannot invalidate a verified truck load and depot return");
        withOptionalRack[0] = new CollectionStop(1, 40, 0, 8);
        var pendingTruck = CollectionRoutePlanner.Plan(withOptionalRack, depot, receiver, 90, 32, false,
            RoadWithPendingRack, fullLoad: 8, depot: depot.Id, seedWindow: new CollectionSeedSearch(), dispatchTruck: true);
        check(pendingTruck.Pending && pendingTruck.Bikes == 0, "A van-sized prefix still waits for enough verified bikes to dispatch a truck");
        var splitLoad = new[] { new CollectionStop(1, 40, 0, 4), new CollectionStop(2, 41, 0, 5), new CollectionStop(3, 55, 0, 1) };
        float RoadWithUnknownThirdRack(int a, int b) => a == 3 || b == 3 ? float.NaN : a == b ? 0 : 50;
        var splitTruck = CollectionRoutePlanner.Plan(splitLoad, depot, receiver, 90, 32, false,
            RoadWithUnknownThirdRack, fullLoad: 8, depot: depot.Id, seedWindow: new CollectionSeedSearch(), dispatchTruck: true);
        check(!splitTruck.Pending && splitTruck.Bikes == 9 && splitTruck.Stops.OrderBy(id => id).SequenceEqual(new[] { 1, 2 }) &&
            splitTruck.Distance == 200, "Two verified racks can form a truck route while a third rack is pending");
        withOptionalRack[0] = new CollectionStop(1, 40, 0, 6);
        var partialVanSearch = new CollectionSeedSearch();
        CollectionPlan PollPartialVan(uint frame) => CollectionRoutePlanner.Plan(withOptionalRack, depot, receiver, 8, 4, false,
            RoadWithPendingRack, minimumBatch: 4, depot: depot.Id, seedWindow: partialVanSearch, frame: frame);
        check(PollPartialVan(0).Pending, "A partial van route waits for pending alternatives");
        var expiredVan = PollPartialVan(2048);
        check(!expiredVan.Pending && expiredVan.Bikes == 6 && expiredVan.Stops.SequenceEqual(new[] { 1 }),
            "A verified partial route is available after its optional alternatives time out");
        var partialWithDetour = new[] { new CollectionStop(1, 10, 0, 2), new CollectionStop(2, 15, 0, 2), new CollectionStop(3, 20, 0, 1) };
        var distances = new[,] { { 0, 20, 45, 27 }, { 20, 0, 25, 7 }, { 35, 55, 0, 62 }, { 15, 35, 60, 0 } };
        var detourPending = true;
        float DetourRoad(int a, int b) => detourPending && (a == 3 || b == 3) ? float.NaN : distances[Math.Max(0, a), Math.Max(0, b)];
        var detourSearch = new CollectionSeedSearch();
        CollectionPlan PollDetour(CollectionStop[] available, uint frame) => CollectionRoutePlanner.Plan(available, depot, depot, 8, 4, false,
            DetourRoad, budget: 100, minimumBatch: 4, depot: depot.Id, seedWindow: detourSearch, frame: frame);
        check(PollDetour(partialWithDetour, 0).Pending, "Wait while an unresolved alternative could improve a verified partial load");
        detourPending = false;
        var retainedPartial = PollDetour(partialWithDetour, 512);
        check(!retainedPartial.Pending && retainedPartial.Bikes == 4 && retainedPartial.Distance == 80 &&
            retainedPartial.Stops.SequenceEqual(new[] { 1, 2 }), "A new greedy detour cannot erase the verified partial route");
        check(PollDetour(partialWithDetour.Where(stop => stop.Id != 2).ToArray(), 1024).Bikes == 0,
            "A retained route cannot use a rack whose bikes are gone");
        var lastRack = CollectionSeedSearch.MaxRackGroups;
        var stalledStops = Enumerable.Range(1,lastRack).Select(i=>new CollectionStop(i,i,0,8)).ToArray();
        var stalledSearch = new CollectionSeedSearch();
        CollectionPlan? lastPlan = null;
        for (uint frame = 0; frame <= CollectionSeedSearch.SweepLifetime(lastRack); frame += 512)
        {
            lastPlan = CollectionRoutePlanner.Plan(stalledStops,depot,depot,8,1,false,
                (a,b)=>(a>0&&a!=lastRack)||(b>0&&b!=lastRack)?float.NaN:10,
                seedWindow:stalledSearch,frame:frame);
            if (!lastPlan.Pending) break;
        }
        check(lastPlan?.Anchor==lastRack&&lastPlan.Bikes==8,
            "A complete draft sweep reaches the final rack even when every earlier page times out");
        float Direct(int a,int b)=>Math.Abs((a<0?0:a==1?10:a==2?50:a==3?1000:1800)-(b<0?0:b==1?10:b==2?50:b==3?1000:1800));
        var observed=new[]{new CollectionStop(1,10,0,11),new CollectionStop(2,50,0,8),new CollectionStop(3,1000,0,1),new CollectionStop(4,1800,0,1)};
        var compact=CollectionRoutePlanner.Plan(observed,depot,depot,90,32,false,Direct);
        check(!compact.Pending&&compact.Bikes==19&&compact.Stops.SequenceEqual(new[]{1,2}),"Collect 19 nearby bikes without two distant single-bike detours");
        check(compact.Pickups[1]==11&&compact.Pickups[2]==8,"Manifest preserves the planned quantity at each stop");
        // A cheap isolated pickup must not prevent a useful nearby batch.
        var batchStops=new[]{new CollectionStop(1,0,0,1),new CollectionStop(2,500,0,8)};
        float BatchRoad(int a,int b)=>Math.Abs((a==2?500:0)-(b==2?500:0));
        var batch=CollectionRoutePlanner.Plan(batchStops,depot,depot,8,8,false,BatchRoad,4500,false,4);
        check(!batch.Pending&&batch.Bikes==8&&batch.Stops.First()==2,"Dispatch finds a useful batch instead of the cheap isolated single-bike seed");
        var single=CollectionRoutePlanner.Plan(batchStops.Take(1).ToArray(),depot,depot,8,8,false,BatchRoad,4500,false,4);
        check(!single.Pending&&single.Bikes==0&&single.Stops.Count==0,"A fresh van cannot dispatch for a single available bike");
        var pair=CollectionRoutePlanner.Plan(new[]{new CollectionStop(1,0,0,2)},depot,depot,8,8,false,BatchRoad,4500,false,4);
        check(pair.Bikes==0,"Two-bike manifests wait for a useful batch");
        var limited=CollectionRoutePlanner.Plan(batchStops,depot,depot,3,8,false,BatchRoad,4500,false,4);
        check(limited.Bikes==0,"A receiver with fewer than the minimum free docks does not trigger a tiny trip");
        var loadedSmall=CollectionRoutePlanner.Plan(batchStops.Take(1).ToArray(),depot,depot,1,8,false,BatchRoad,4500,true);
        check(loadedSmall.Bikes==1,"An already loaded van can still collect a nearby single bike without a new dispatch");
        check(DistributionPolicy.MinimumDispatchLoad(8)==4&&DistributionPolicy.MinimumDispatchLoad(3)==2,"Minimum fresh manifest is half a van rounded up, never below two");
        var waitingBatch=CollectionRoutePlanner.Plan(batchStops,depot,depot,8,8,false,(a,b)=>a==2||b==2?float.NaN:0,4500,false,4);
        check(waitingBatch.Pending,"Unknown native routes postpone a useful batch rather than dispatching the known single bike");
        var localSingles=new[]{new CollectionStop(1,0,0,1),new CollectionStop(2,1,0,1),new CollectionStop(3,2,0,1),new CollectionStop(4,3,0,1)};
        var groupedSingles=CollectionRoutePlanner.Plan(localSingles,depot,depot,8,8,false,(a,b)=>Math.Abs(a-b),4500,false,4);
        check(groupedSingles.Bikes==4,"Four nearby individual returns can form one useful dispatch");
        var inventory=new ProviderInventory(30);
        for(var n=0;n<30;n++){check(inventory.TryReserve("renter-"+n,out var token)&&inventory.MarkRented(token),"Establish actual free receiving capacity");}
        check(inventory.TryReserveInbound("round",19)&&inventory.ResizeInbound("round",21)&&inventory.Inbound==21,"Top-up expands exactly one inbound reservation");
        check(!inventory.ResizeInbound("round",31)&&inventory.Inbound==21,"Failed resize preserves the original inbound reservation");
        check(inventory.ResizeInbound("round",8)&&inventory.Inbound==8,"Partial reservations shrink receiving claims");
        var dense=CollectionRoutePlanner.Plan(new[]{new CollectionStop(1,10,0,150)},depot,depot,120,32,false,Direct);
        check(dense.Bikes==120,"Truck manifest can reserve 120 and never exceeds that limit at a dense stop");
        check(CollectionRoutePlanner.Plan(observed,depot,depot,7,32,false,Direct).Bikes==7,"Receiving slots can constrain the manifest below vehicle size");
        check(CollectionRoutePlanner.Plan(observed,depot,depot,90,1,false,Direct).Stops.Count==1,"Stop budget bounds a route");
        var pending=CollectionRoutePlanner.Plan(observed,depot,depot,90,32,false,(a,b)=>b==2?float.NaN:Direct(a,b));
        check(pending.Pending,"Unresolved shortlisted road costs postpone dispatch");
        var disconnected=CollectionRoutePlanner.Plan(observed,depot,depot,90,32,false,(a,b)=>b==1?float.PositiveInfinity:Direct(a,b));
        check(!disconnected.Pending&&!disconnected.Stops.Contains(1),"Unreachable roads cannot become zero-cost pickups");
        var asymmetric=CollectionRoutePlanner.Plan(observed.Take(2).ToArray(),depot,depot,8,8,false,(a,b)=>a==-1&&b==1?3000:Direct(a,b));
        check(asymmetric.Stops.First()==2,"Directed road distance overrides the geographically nearest stop");
        var topup=CollectionRoutePlanner.Plan(new[]{new CollectionStop(3,1000,0,1)},depot,depot,71,32,false,Direct,4500,true);
        check(CollectionRoutePlanner.Plan(observed,depot,depot,90,32,false,Direct,0,true).Bikes==0,"Exhausted route budget cannot add any pickups");
        check(topup.Bikes==0,"A loaded truck does not start a distant one-bike top-up");
        check(DistributionPolicy.CollectorCapacity(452,true)==120,"New large-station trucks have 120 capacity");
        check(!DistributionPolicy.UseHeavy(8,8)&&DistributionPolicy.UseHeavy(9,8),"Eight actually reserved bikes use a van; nine use a truck");
        check(!DistributionPolicy.UseHeavy(4,8),"Partial reservations downgrade to van size");
    }
}
