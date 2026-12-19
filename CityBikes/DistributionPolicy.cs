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

    public static bool ValidCurbArrival(bool linkedToRoute, bool sameRoad, bool heavy, float endpointDistance, float driveLaneDistance) =>
        !heavy && ValidLoadingArrival(linkedToRoute, endpointDistance) && ValidLoadingArrival(sameRoad, driveLaneDistance);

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
    public static int CollectorCapacity(int stationCapacity,bool heavyReady,int vanCapacity) =>
        stationCapacity>=100&&heavyReady?TruckCapacity:vanCapacity;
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
    public static uint EmptyFailureReceiverCooldown(int tourState)=>tourState==0?0u:8192u;
    public static DistributionFailureAction FailureAction(bool loadingPending, int cargo, bool vanLive, bool recovering) =>
        loadingPending ? DistributionFailureAction.AwaitLoading : cargo == 0 ? DistributionFailureAction.RetireEmpty :
        !vanLive ? DistributionFailureAction.RecoverCargo : recovering ? DistributionFailureAction.RetryRecovery : DistributionFailureAction.RerouteDelivery;
    public static int PickupAllowance(bool night,bool returnedAvailable,int free,int deficit,int limit) =>
        Math.Max(0,Math.Min(limit,Math.Min(free,night&&returnedAvailable?free:deficit)));
    public static int DonorAllowance(int deficit,int returns,int limit) => Math.Max(0,Math.Min(limit-returns,deficit-returns));
    public static bool ValidRoadAccess(bool sameRoad, bool connectedRoad, float distance) =>
        (sameRoad || connectedRoad) && !float.IsNaN(distance) && distance >= 0 && distance <= 30;
    public static bool ValidArrival(bool associated, bool pathEnd, float distance, float targetMoved) => associated && pathEnd && !float.IsNaN(distance) && distance <= 30 && targetMoved <= 1;
    public static bool IsNight(double hour, int start, int end) =>
        start < end ? hour >= start && hour < end : hour >= start || hour < end;
    public static int Target(int capacity, bool night, int dayPercent, int nightPercent) =>
        Math.Max(1, (int)Math.Ceiling(capacity * (night ? nightPercent : dayPercent) / 100.0));
    public const int DefaultVanCapacity = 16;
    public const int OrdinaryRefillPriority = 2;

    public static int DayReliefTrigger(bool underground, int shortagePercent, int targetPercent) =>
        underground ? Math.Min(targetPercent, Math.Max(30, shortagePercent)) : shortagePercent;

    public static int DayRefillPriority(bool underground, int projectedStock, int capacity, int triggerPercent)
    {
        if (projectedStock == 0) return 0;
        return underground && NeedsRelief(projectedStock, capacity, triggerPercent) ? 1 : OrdinaryRefillPriority;
    }

    public static int RefillLoadLimit(bool underground, bool night, int collectorCapacity) =>
        underground && !night ? Math.Min(60, collectorCapacity) : collectorCapacity;

    public static bool ContinueRelief(int available, int capacity, int trigger, int target, bool active) =>
        active ? available < Target(capacity, false, target, target) : NeedsRelief(available, capacity, trigger);
    public static bool NeedsRelief(int available, int capacity, int percent) => available * 100L < capacity * (long)percent;
}

// Measures actual displacement across route retries; issuing another path is not progress.
internal sealed class VanProgressWatchdog
{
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
        Known && frame-Frame>65536 && DistributionPolicy.RetireTimedOutVan(owned,motionKnown,speedSquared);
}


internal enum PickupCompletion { Wait, Load, Release }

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
