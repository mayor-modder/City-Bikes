using System;
using System.Collections.Generic;
using System.Linq;
namespace Bikeshareprototype;

internal sealed class CandidateWindow
{
    private readonly int _limit;
    private readonly uint _waitFrames;
    private int _offset;
    private uint? _pendingSince;
    public CandidateWindow(int limit=16,uint waitFrames=8192) { _limit=limit; _waitFrames=waitFrames; }
    public bool WaitExpired(uint frame) => _pendingSince.HasValue && frame-_pendingSince.Value >= _waitFrames;

    public IEnumerable<T> Batch<T>(IReadOnlyList<T> ranked)
    {
        if (_offset >= ranked.Count) Reset();
        for (int i = _offset; i < Math.Min(ranked.Count, _offset + _limit); i++)
            yield return ranked[i];
    }

    public bool AfterAttempt(int count, bool pending, uint frame)
    {
        // Poll asynchronous road estimates before leaving this page, but a stalled page must yield.
        if (pending)
        {
            _pendingSince ??= frame;
            if (!WaitExpired(frame)) return true;
        }
        _pendingSince = null;
        _offset = _offset + _limit < count ? _offset + _limit : 0;
        return _offset != 0;
    }

    public void Reset() { _offset = 0; _pendingSince = null; }
}

// Pin identities for one pass while callers check live eligibility on each page.
internal sealed class CandidateSweep<T>
{
    private readonly CandidateWindow _pages;
    private T[]? _ranking;
    public CandidateSweep(int pageSize = 16, uint waitFrames = 8192) =>
        _pages = new CandidateWindow(pageSize, waitFrames);

    public int Count => _ranking?.Length ?? 0;
    public IEnumerable<T> Batch(Func<IEnumerable<T>> rank) =>
        _pages.Batch(_ranking ??= rank().ToArray());
    public bool WaitExpired(uint frame) => _pages.WaitExpired(frame);

    public bool AfterAttempt(bool pending, uint frame)
    {
        if (_pages.AfterAttempt(Count, pending, frame)) return true;
        _ranking = null;
        return false;
    }

    public void Reset()
    {
        _ranking = null;
        _pages.Reset();
    }
}
internal enum ObsoleteRouteAction { Wait, Replan, Fail }
internal enum DistributionFailureAction { AwaitLoading, RetireEmpty, RecoverCargo, RetryRecovery, RerouteDelivery }
internal static class DistributionPolicy
{
    public static int TourWorkPriority(int state,bool loaded)=>loaded?(state==1||state==3?0:1):2;
    internal const float LoadingClearance = 12f;
    internal const float TruckLoadingClearance = 22f;
    internal const float LoadingEndpointTolerance = 3f;
    public static bool ValidOffStreetStop(bool buildingOwned, float centreDistance, float streetWidth, float entryLength, float exitLength, bool heavy = false) =>
        buildingOwned && !float.IsNaN(centreDistance) && !float.IsInfinity(centreDistance) && !float.IsNaN(streetWidth) && !float.IsInfinity(streetWidth) && streetWidth > 0 &&
        centreDistance >= streetWidth / 2 + RequiredLoadingClearance(heavy) &&
        !float.IsInfinity(entryLength) && !float.IsInfinity(exitLength) &&
        entryLength >= RequiredLoadingClearance(heavy) && exitLength >= RequiredLoadingClearance(heavy);

    private static float RequiredLoadingClearance(bool heavy) => heavy ? TruckLoadingClearance : LoadingClearance;

    public static PickupCompletion FinishPickup(bool removed, bool vanOnSite, bool expired) =>
        !vanOnSite ? PickupCompletion.Release : removed ? PickupCompletion.Load :
        expired ? PickupCompletion.Release : PickupCompletion.Wait;

    public static bool ValidLoadingArrival(bool onLoadingLane, float endpointDistance) =>
        onLoadingLane && endpointDistance >= 0 && endpointDistance <= LoadingEndpointTolerance;

    internal static bool CanRecheckStationArrival(int state, bool spawned, bool sameTarget, bool pathEnd, float delta) =>
        (state == 1 || state == 2) && spawned && sameTarget && pathEnd && delta >= 0 && delta <= 1;

    // A one-lane continuation can keep the previous stop's EndReached bit.
    // Only a new leg with physical travel left may ask navigation to check again.
    public static bool RecheckSameLaneEnd(int elements, bool onLane, bool rechecked,
        float gap, float start, float end, float current) =>
        elements == 1 && onLane && !rechecked && gap > LoadingEndpointTolerance && !float.IsInfinity(gap) &&
        start >= 0 && start <= 1 && end >= 0 && end <= 1 && current >= 0 && current <= 1 &&
        (end - start) * (end - current) > 0;

    public static bool ValidCurbArrival(bool linkedToRoute, bool sameRoad, float endpointDistance, float driveLaneDistance) =>
        ValidLoadingArrival(linkedToRoute, endpointDistance) && ValidLoadingArrival(sameRoad, driveLaneDistance);

    public static bool ValidLoadingAccess(bool highway,bool connected,float walk) => !highway&&connected&&!float.IsNaN(walk)&&!float.IsInfinity(walk)&&walk>=0&&walk<=200;
    public static string VehicleTitle(bool heavy) => heavy?"City Bikes Distribution Truck":"City Bikes Distribution Van";
    public static int ReceivingSlots(int sharedFree,int nativeCapacity,int nativeParked,int inbound,int stored=0) =>
        sharedFree<0||nativeCapacity<0||nativeParked<0||inbound<0||stored<0?0:
        Math.Max(0,Math.Min(sharedFree,nativeCapacity-nativeParked-inbound-stored));
    public static int VanDispatchTarget(int vanCapacity) => Math.Min(vanCapacity, 8);
    public static int MinimumDispatchLoad(int vanCapacity, bool urgent = false)
    {
        int target = VanDispatchTarget(vanCapacity);
        return urgent ? 1 : Math.Min(target, Math.Max(2, (target + 1) / 2));
    }
    // Called for an obsolete path only, after checking native failure and stuck flags.
    public static ObsoleteRouteAction ObsoleteRoute(bool pending, bool requiresNewPath, bool retried, bool atEnd) =>
        pending ? ObsoleteRouteAction.Wait :
        requiresNewPath && !retried && !atEnd ? ObsoleteRouteAction.Replan : ObsoleteRouteAction.Fail;

    public static bool MissingCollector(bool live,int state)=>!live&&(state==1||state==2||state==3);
    public static bool CanDispatch(int reserved, int vanCapacity, double elapsed, double wait, bool urgent = false) =>
        urgent ? reserved > 0 : reserved >= VanDispatchTarget(vanCapacity) ||
            reserved >= MinimumDispatchLoad(vanCapacity) && elapsed >= wait;

    public static int RecoveryCollectorLimit(int maxCollectors, bool emptyReceiver, bool urgentDispatchPending)
    {
        if (!emptyReceiver) return maxCollectors;
        if (maxCollectors == 1) return urgentDispatchPending ? 0 : 1;
        return maxCollectors / 2;
    }
    internal static bool RetryPending(uint frame, uint retryAt) =>
        retryAt != 0 && unchecked((int)(retryAt - frame)) > 0;
    public static int DeliverySize(int cargo, int slots) => Math.Max(0, Math.Min(cargo, slots));
    public static bool CanReceiveLoad(int cargo,int slots) => cargo>0&&slots>=cargo;
    public static bool WithinDeliveryBudget(float there,float back,float travelled,float budget,float fallback,bool wider) =>
        !float.IsNaN(there)&&!float.IsInfinity(there)&&there>=0 &&
        (wider?there<=fallback:!float.IsNaN(back)&&!float.IsInfinity(back)&&back>=0&&travelled+there+back<=budget);
    public static bool UsesCollectorSlot(int state,bool vanLive)=>state==0||vanLive&&(state==1||state==2||state==3);
    public static bool UseHeavy(int reserved,int vanCapacity) => reserved>vanCapacity;
    public const int TruckCapacity = 120;
    public static int CollectorCapacity(int stationCapacity, bool truckAccess) =>
        stationCapacity > VanCapacity && truckAccess ? TruckCapacity : VanCapacity;
    public static bool CanRestoreMissingCredit(bool exists,bool stationStock,int service,int inventory) =>
        !exists&&!stationStock&&inventory>=0&&inventory<=4&&
        (service==0||service==1||service==2||service==5||service==6);
    // Native BuildingUtils.MAX_ROAD_CONNECTION_DISTANCE is 8.4m beyond the road half-width.
    public static bool ValidStationAccess(float frontDistance,float roadWidth) =>
        !float.IsNaN(frontDistance)&&!float.IsInfinity(frontDistance)&&frontDistance>=0&&
        !float.IsNaN(roadWidth)&&!float.IsInfinity(roadWidth)&&roadWidth>=0&&frontDistance<=roadWidth*0.5f+8.4f;
    // A station set back from the curb needs a reciprocal, walkable road
    // connection. Avoid stale road links after a move and stacked networks.
    public static bool ValidStationWalk(float frontDistance,float roadWidth,float rise,bool linked) =>
        linked && roadWidth > 0 && !float.IsInfinity(roadWidth) &&
        frontDistance >= 0 && frontDistance <= roadWidth * .5f + 24f && Math.Abs(rise) <= 6f;
    public static bool RequiresPhysicalRecovery(bool rented,bool remoteReused) => rented||remoteReused;
    public static bool CanFaultGarage(string action,bool sessionMatches,bool ownGarage,bool hasCargo,bool arrived) =>
        action=="fullReceiver"&&sessionMatches&&ownGarage&&hasCargo&&arrived;
    public static bool CanFaultReceiver(string action,bool sessionMatches,bool ownStation,bool hasCargo,bool deliveryToReceiver) =>
        (action=="moveReceiver"||action=="removeReceiver")&&sessionMatches&&ownStation&&hasCargo&&deliveryToReceiver;
    public static bool RetireTimedOutVan(bool owned, bool motionKnown, float speedSquared) =>
        owned && motionKnown && speedSquared >= 0 && speedSquared <= 0.01f;
    public static bool OwnsClaim(string owner, string operation) => owner.Length > 0 && owner == operation;
    public static bool CanServeOtherStation(bool sameStation,bool ownRelief,int stored,int inbound,int target)=>
        sameStation||!ownRelief||stored+inbound>=target;
    public static bool FailureInvalidatesReceiver(int tourState)=>tourState==1;
    public static uint EmptyFailureReceiverCooldown(int tourState)=>tourState==1?8192u:0u;
    public static DistributionFailureAction FailureAction(bool loadingPending, int cargo, bool vanLive, bool recovering) =>
        loadingPending ? DistributionFailureAction.AwaitLoading : cargo == 0 ? DistributionFailureAction.RetireEmpty :
        !vanLive ? DistributionFailureAction.RecoverCargo : recovering ? DistributionFailureAction.RetryRecovery : DistributionFailureAction.RerouteDelivery;
    public static int PickupAllowance(bool night, bool returnedAvailable, int free, int deficit, int limit, bool urgent = false) =>
        Math.Max(0, Math.Min(limit, urgent || night && returnedAvailable ? free : Math.Min(free, deficit)));
    public static int DonorAllowance(int deficit,int returns,int limit) => Math.Max(0,Math.Min(limit-returns,deficit-returns));
    public static bool ValidRoadAccess(bool sameRoad, bool connectedRoad, float distance) =>
        (sameRoad || connectedRoad) && !float.IsNaN(distance) && distance >= 0 && distance <= 30;
    public static bool ValidArrival(bool associated, bool pathEnd, float distance, float targetMoved) => associated && pathEnd && !float.IsNaN(distance) && distance <= 30 && targetMoved <= 1;
    public static bool IsNight(double hour, int start, int end) =>
        start < end ? hour >= start && hour < end : hour >= start || hour < end;
    public static int Target(int capacity, bool night, int dayPercent, int nightPercent) =>
        Math.Max(1, (int)Math.Ceiling(capacity * (night ? nightPercent : dayPercent) / 100.0));
    private const uint LocalSearchFrames = 4096;

    // The refill goal is higher than the shortage threshold. Once local
    // searches have failed, share up to half that buffer with an empty station.
    internal static int DonorReserve(int capacity, bool night, int trigger, int dayTarget, int nightTarget,
        uint waitingFrames)
    {
        if (!night && waitingFrames >= LocalSearchFrames)
            dayTarget = (trigger + dayTarget + 1) / 2;
        return Target(capacity, night, dayTarget, nightTarget);
    }

    // Give local routes a head start. A cross-town trip for one or two
    // bikes can occupy a delivery slot for hours.
    internal static bool CanExtendRefill(int collectors, int extendedTrips) =>
        extendedTrips < Math.Max(1, collectors / 2);

    // A loaded truck can take several game hours to get back from the racks.
    // Start that search at the daytime relief threshold, before the last bike goes.
    internal static bool LowForTruck(bool night, int inbound, int stored, int capacity, int trigger) =>
        !night && inbound == 0 && NeedsRelief(stored, capacity, trigger);

    internal static int RefillBudget(int configured, int directLoad, uint waitingFrames, bool reliefTruck = false) =>
        reliefTruck || (waitingFrames >= LocalSearchFrames && directLoad >= VanDispatchTarget(VanCapacity))
            ? Math.Max(configured, 12000) : configured;

    internal static bool EnoughForDistance(float distance, int configured, int planned, int reserved) =>
        distance <= configured || reserved >= (UseHeavy(planned, VanCapacity) ? VanCapacity + 1 : VanDispatchTarget(VanCapacity));

    internal static IEnumerable<(T Source, bool Direct)> DispatchSources<T>(
        IReadOnlyList<T> nearestFirst, Func<T, int>? directLoad, uint attempt = 0)
    {
        if (directLoad != null)
        {
            var donors = nearestFirst.Select((source, index) => (source, index, count: directLoad(source)))
                .Where(donor => donor.count > 0).ToArray();
            if (donors.Length > 0)
            {
                var largest = donors.OrderByDescending(donor => donor.count).First();
                yield return (largest.source, true);
                // A long round trip can exceed the road budget even if the donor
                // looks close on the map. Also try the nearest other surplus.
                var others = donors.Where(d => d.index != largest.index).ToArray();
                if (others.Length > 0) yield return (others[0].source, true);
                // Rotate through the remaining depots in case both roads fail.
                if (others.Length > 1)
                    yield return (others[1 + (int)(attempt % (uint)(others.Length - 1))].source, true);
            }
        }
        foreach (var source in nearestFirst.Take(3)) yield return (source, false);
    }

    public const int VanCapacity = 16;
    public const int OrdinaryRefillPriority = 2;

    public static int DayReliefTrigger(bool underground, int shortagePercent, int targetPercent) =>
        underground ? Math.Min(targetPercent, Math.Max(30, shortagePercent)) : shortagePercent;

    public static int DayRefillPriority(bool underground, int projectedStock, int capacity, int triggerPercent)
    {
        if (projectedStock == 0) return 0;
        return underground && NeedsRelief(projectedStock, capacity, triggerPercent) ? 1 : OrdinaryRefillPriority;
    }

    public static int RefillLoadLimit(bool underground, bool night, int collectorCapacity, bool urgent = false) =>
        underground && !night && !urgent ? Math.Min(60, collectorCapacity) : collectorCapacity;

    public static bool ContinueRelief(int available, int capacity, int trigger, int target, bool active) =>
        active ? available < Target(capacity, false, target, target) : NeedsRelief(available, capacity, trigger);
    public static bool NeedsRelief(int available, int capacity, int percent) => available * 100L < capacity * (long)percent;
}

// Measures actual displacement across route retries; issuing another path is not progress.
internal sealed class VanProgressWatchdog
{
    // Half an in-game hour without moving two metres ties up a delivery slot.
    // This deadline is independent of both street loading and total route time.
    private readonly uint _idleLimit;
    public VanProgressWatchdog(uint ticksPerDay) => _idleLimit = ticksPerDay / 48;
    public bool Known { get; private set; }
    public uint Frame { get; private set; }
    public float X { get; private set; }
    public float Y { get; private set; }
    public float Z { get; private set; }
    public void Restore(bool known,uint frame,float x,float y,float z)
    { Known=known;Frame=frame;X=x;Y=y;Z=z; }
    public bool Observe(uint frame,float x,float y,float z)
    {
        if(float.IsNaN(x)||float.IsInfinity(x)||float.IsNaN(y)||float.IsInfinity(y)||float.IsNaN(z)||float.IsInfinity(z))return false;
        var dx=x-X;var dy=y-Y;var dz=z-Z;
        if(!Known||dx*dx+dy*dy+dz*dz>=4)Restore(true,frame,x,y,z);
        return true;
    }
    public bool Expired(uint frame,bool owned,bool motionKnown,float speedSquared) =>
        Known && frame - Frame > _idleLimit && DistributionPolicy.RetireTimedOutVan(owned, motionKnown, speedSquared);
}


internal enum PickupCompletion { Wait, Load, Release }

// Transient scheduling only. A reservation does not end a stockout until
// there is actually something to rent at the station.
internal sealed class RefillDispatchHistory
{
    // Poll outstanding estimates once, then refresh the stockouts. Each route
    // keeps its own longer search window independently of the station list.
    public readonly CandidateSweep<string> Receivers = new(waitFrames: CollectionSeedSearch.DispatchIntervalFrames);
    private readonly Dictionary<string, uint> _emptySince = new();
    private readonly Dictionary<string, uint> _truckStops = new();

    public void Clear()
    {
        Receivers.Reset();
        _emptySince.Clear();
        _truckStops.Clear();
    }

    public void Observe(string station, bool empty, uint frame)
    {
        if (!empty) _emptySince.Remove(station);
        else if (!_emptySince.ContainsKey(station)) _emptySince.Add(station, frame);
    }

    public void ObserveStock(string station, int available, int capacity, uint frame)
    {
        // A single bike can be gone before the next dispatch. Keep an existing
        // wait until 5% of the docks or half a van is available, whichever is less.
        var refill = Math.Min((capacity + 19) / 20, DistributionPolicy.VanCapacity / 2);
        if (available == 0 || available >= refill) Observe(station, available == 0, frame);
    }

    public uint EmptyFor(string station, uint frame) =>
        _emptySince.TryGetValue(station, out var since) ? unchecked(frame - since) : 0;

    // A truck getting stuck at a specific pickup does not invalidate van access.
    public void TruckFailed(string stop, uint frame) => _truckStops[stop] = frame;

    public bool CanCollect(string stop, bool heavy, uint frame)
    {
        if (!heavy || !_truckStops.TryGetValue(stop, out var failedAt)) return true;
        if (unchecked(frame - failedAt) < 4096) return false;
        _truckStops.Remove(stop);
        return true;
    }
}

internal sealed class LoadingDwell
{
    private uint? _started;
    private float _x, _y, _z;

    public void Observe(uint frame, bool atStreetStop, float x, float y, float z)
    {
        var dx = x - _x;
        var dy = y - _y;
        var dz = z - _z;
        if (_started.HasValue && dx * dx + dy * dy + dz * dz >= 4f) _started = null;
        if (atStreetStop && !_started.HasValue)
        {
            _started = frame;
            _x = x;
            _y = y;
            _z = z;
        }
    }

    public bool Expired(uint frame, uint limit, uint updateInterval) =>
        _started.HasValue && unchecked(frame - _started.Value) >= limit - updateInterval;
}
