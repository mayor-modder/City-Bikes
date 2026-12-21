using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
namespace Bikeshareprototype;

internal sealed class CollectionAnchor
{
    public string Key="";
    public Entity Target = default;
    public float3 Position;
    public Entity RoadLane;
    public float CurvePosition;

    public bool MatchesArea(Entity lane, float curve, float3 position) =>
        RoadLane.Equals(lane) && CurvePosition == curve && Position.Equals(position);
}

internal sealed class DistributionTour
{
    public string Id = "", DestinationEpoch = "", SourceEpoch = "", Reason = "";
    public List<string> Assets = new List<string>();
    public int Capacity;
    public bool Night;
    public int ExtraBatches, PlannedStops;
    public float PlannedDistance;
    public uint PlanningStarted;
    public bool Heavy;
    public bool LocalRound, DeliveryPending, WiderDelivery;
    public Entity CollectionArea;
    public CollectionAnchor? PlannedArea = null; // Transient, never restore cached route estimates.
    public float3 AreaPosition;
    public float Locality, TripBudget, FallbackDistance;
    public double WaitMinutes;
    public bool PickupPlanning;
    public int PickupFailures, BatchTarget;
    public float WaitThreshold;
    public int Index, State, Retries; // 0 pickups, 1 deliveries, 2 depot return, 3 recovery rendezvous
    public uint RetryAt;
    public RecoveryProgress Progress = new RecoveryProgress();
    public bool PickupAccessChecked = false; // A fresh check is required after a load or change of custody.
    public int RecoveryDepotCursor; // Transient search position; cargo custody is saved separately.
    public string PendingDepotEpoch = "";
    public string FailedRecoveryDepot = ""; // Transient. Let other depots try a failed departure.
    public uint FailedRecoveryAt;
    public uint PendingDepotSince;
    public readonly CandidateSweep<string> DeliveryReceivers = new CandidateSweep<string>();
    public string DeliverySearchDepot = "";
    public bool SearchingWiderDelivery;

    // A failed approach is specific to this trip. Other vehicles can still
    // deliver to the same station, even while this one tries alternatives.
    private Dictionary<string, uint>? _failedReceivers;
    public void RejectReceiver(uint frame)
    {
        if (DestinationEpoch.Length != 0)
            (_failedReceivers ??= new Dictionary<string, uint>())[DestinationEpoch] = frame;
        DeliveryReceivers.Reset();
        SearchingWiderDelivery = false;
    }

    public bool CanTryReceiver(string epoch, uint frame) =>
        _failedReceivers == null || !_failedReceivers.TryGetValue(epoch, out var since) ||
        unchecked(frame - since) >= CargoDepotPolicy.RouteEstimateLifetime;

    public void DeliveryRouteStarted(uint frame)
    {
        RetryAt = frame;
        DeliveryPending = false;
    }
    public Entity Recovery;
    public float3 RecoveryPosition;
    public bool RecoveryPositionKnown;
}
