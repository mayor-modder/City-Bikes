using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
namespace Bikeshareprototype;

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
    public Entity Recovery;
    public float3 RecoveryPosition;
    public bool RecoveryPositionKnown;
}
