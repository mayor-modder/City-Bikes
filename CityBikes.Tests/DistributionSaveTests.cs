using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Serialization.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace Bikeshareprototype
{
    // Compile the production reader/writer with a small serializer transport. This
    // exercises field order, old-schema gates and entity remapping without a game.
    public partial class BikeshareProbeSystem
    {
        private readonly Dictionary<string,DistributionTour> _tours=new();
        private readonly HashSet<string> _reliefStations=new();
        private readonly CollectionWaitBook _collectionWaits=new();
        private DistributionSettings _distribution=new();
        private bool _distributionRestored;
        private static void CheckCount(int count){if(count<0||count>100000)throw new InvalidOperationException();}
        public static void TestDistributionSaves(Action<bool,string> check)
        {
            for(var schema=1;schema<=6;schema++)
            {
                var wire=new SaveWire();
                wire.Write("{\"vanCapacity\":8,\"nightStart\":2,\"nightEnd\":6}");
                if(schema>=2){wire.Write(1);wire.Write("receiver");}
                wire.Write(1);
                wire.Write("old-tour");wire.Write("source");wire.Write("receiver");wire.Write("carrying bikes");
                wire.Write(1);wire.Write(1);wire.Write(3);wire.Write(123u);wire.Write(new Entity{Index=10,Version=2});
                if(schema>=4){wire.Write(new float3{ x=12,y=2,z=34 });wire.Write(true);}
                if(schema>=6){wire.Write(200);wire.Write(true);}
                wire.Write(2);wire.Write("loaded-a");wire.Write("loaded-b");
                var loaded=new BikeshareProbeSystem();loaded.DeserializeDistribution(wire,schema);
                var tour=loaded._tours["old-tour"];
                check(wire.AtEnd&&loaded._distributionRestored,$"Schema {schema} consumes exactly its existing record layout");
                check(!tour.LocalRound&&tour.ExtraBatches==2&&tour.Assets.SequenceEqual(new[]{"loaded-a","loaded-b"}),$"Schema {schema} preserves legacy manifests without inventing a collection area");
                check(tour.Recovery.Index==1010&&tour.Recovery.Version==2,$"Schema {schema} recovery entities use serializer remapping");
                check(tour.Capacity==(schema>=6?200:16) && loaded._distribution.nightStart==2 && loaded._distribution.nightEnd==6,
                    $"Schema {schema} uses current vans without changing trucks or collection hours");
                check(loaded._distribution.partialWaitMinutes==5&&loaded._distribution.localityMetres==750&&loaded._distribution.tripBudgetMetres==2500,$"Schema {schema} migrates only new local settings");
            }
            foreach (int capacity in new[] { 8, 16, 25 })
            {
                var previous = new BikeshareProbeSystem();
                var cargo = Enumerable.Range(0, capacity).Select(i => $"loaded-{i}").ToList();
                previous._tours.Add("van", new DistributionTour
                {
                    Id = "van", SourceEpoch = "source", DestinationEpoch = "receiver",
                    Capacity = capacity, State = 1, Index = capacity, Assets = cargo
                });
                var wire = new SaveWire();
                previous.SerializeDistribution(wire);
                var vanWorld = new BikeshareProbeSystem();
                vanWorld.DeserializeDistribution(wire, 7);
                var van = vanWorld._tours["van"];
                check(wire.AtEnd && !van.Heavy && van.Capacity == Math.Max(16, capacity) &&
                    van.Index == capacity && van.Assets.SequenceEqual(cargo),
                    $"A {capacity}-space van restores the same cargo and can finish its trip");
            }
            foreach (int capacity in new[] { 90, 120, 200 })
            {
                var truck = new BikeshareProbeSystem();
                var cargo = Enumerable.Range(0, capacity).Select(i => $"bike-{i}").ToList();
                truck._tours.Add("truck", new DistributionTour
                {
                    Id = "truck", SourceEpoch = "source", DestinationEpoch = "receiver",
                    Capacity = capacity, Heavy = true, State = 1, Index = capacity, Assets = cargo
                });
                var truckSave = new SaveWire();
                truck.SerializeDistribution(truckSave);
                var loaded = new BikeshareProbeSystem();
                loaded.DeserializeDistribution(truckSave, 9);
                var restoredTruck = loaded._tours["truck"];
                check(truckSave.AtEnd && restoredTruck.Heavy && restoredTruck.Capacity == capacity &&
                    restoredTruck.Index == capacity && restoredTruck.Assets.SequenceEqual(cargo),
                    $"A saved {capacity}-vehicle truck retains its original capacity and every bike");
            }
            var recovering = new BikeshareProbeSystem();
            foreach (var kind in new[] { "activeRental", "withdrawnOffer", "uncollectedOffer", "unfinishedLoading" })
                recovering._providerLeases.Add(kind, new ProviderLease { ServiceState = 6, RecoveryKind = kind });
            recovering._providerLeases.Add("live", new ProviderLease { ServiceState = 0, RecoveryKind = "activeRental" });
            var recoveryWire = new SaveWire();
            recovering.SerializeDistribution(recoveryWire);
            var resumedCredits = new BikeshareProbeSystem();
            foreach (var pair in recovering._providerLeases)
                resumedCredits._providerLeases.Add(pair.Key, new ProviderLease { ServiceState = pair.Value.ServiceState });
            resumedCredits._providerLeases.Add("old", new ProviderLease { ServiceState = 6 });
            resumedCredits.DeserializeDistribution(recoveryWire, 9);
            foreach (var pair in resumedCredits._providerLeases)
                check(pair.Value.RecoveryKind == (pair.Key is "live" or "old" ? "" : pair.Key),
                    $"Recovery category follows only the waiting credit through reload ({pair.Key})");
            check(recoveryWire.AtEnd, "Recovery evidence does not change the binary save layout");

            var interrupted = new BikeshareProbeSystem();
            var restoredParking = new BikeshareProbeSystem();
            foreach (var stage in new[] { InterruptedParking.Finish, InterruptedParking.Search, InterruptedParking.Garage })
            {
                interrupted._providerLeases.Add(stage.ToString(), new ProviderLease { Rented = true, ParkingCheck = stage });
                restoredParking._providerLeases.Add(stage.ToString(), new ProviderLease { Rented = true });
            }
            interrupted._providerLeases.Add("other", new ProviderLease { ParkingCheck = InterruptedParking.Search });
            restoredParking._providerLeases.Add("other", new ProviderLease { Rented = true });
            interrupted._providerLeases.Add("finished", new ProviderLease { Rented = true, ParkingCheck = InterruptedParking.Garage });
            restoredParking._providerLeases.Add("finished", new ProviderLease { ServiceState = 1, Rented = true });
            interrupted._providerLeases.Add("gone", new ProviderLease { Rented = true, ParkingCheck = InterruptedParking.Search });
            var parking = new SaveWire();
            interrupted.SerializeDistribution(parking);
            restoredParking.DeserializeDistribution(parking, 9);
            check(parking.AtEnd && restoredParking._providerLeases.Count == 5, "No new lease or binary field for parking checks");
            foreach (var pair in restoredParking._providerLeases)
                check(pair.Value.ParkingCheck == (pair.Key is "other" or "finished" ? InterruptedParking.None :
                    interrupted._providerLeases[pair.Key].ParkingCheck), $"Only matching, still active rentals resume parking ({pair.Key})");

            var blocked = new BikeshareProbeSystem();
            var lost = new DistributionTour { Id = "lost", Capacity = 8, State = 3, Retries = 900, RetryAt = 21234 };
            lost.Progress.ObserveAccess(false, 113u, 262144u);
            for (int i=0; i<RecoveryProgress.FailureLimit; i++) lost.Progress.RecordFailure();
            blocked._tours.Add(lost.Id,lost);
            blocked._tours.Add("other",new DistributionTour { Id="other", Capacity=8, State=3 });
            var pause=new SaveWire();
            blocked.SerializeDistribution(pause);
            using (var record = System.Text.Json.JsonDocument.Parse(pause.Settings))
            {
                var rows = record.RootElement.GetProperty("recovery");
                var item = rows[0];
                var state = item.GetProperty("progress");
                check(rows.GetArrayLength()==1 && item.GetProperty("id").GetString()=="lost" &&
                    state.GetProperty("blocked").GetBoolean() && state.GetProperty("since").GetUInt32()==113 &&
                    state.GetProperty("failures").GetInt32()==6 &&
                    !record.RootElement.TryGetProperty("vanCapacity", out _),
                    "Persist the actual clock and settings together, independently of the production reader");
            }
            foreach (string bad in new[] {
                pause.Settings.Replace("\"lost\"", "\"nonexistent\""),
                pause.Settings.Replace("\"failures\":6", "\"failures\":7"),
                pause.Settings.Replace("\"since\":113", "\"other\":113")
            })
            {
                var corrupt = new SaveWire();
                blocked.SerializeDistribution(corrupt);
                corrupt.Settings=bad;
                bool invalid=false;
                try { new BikeshareProbeSystem().DeserializeDistribution(corrupt,9); }
                catch (InvalidOperationException) { invalid=true; }
                check(invalid, "An incomplete timer or unknown tour cannot authorize cargo loss");
            }
            var resumed = new BikeshareProbeSystem();
            resumed.DeserializeDistribution(pause,9);
            var clock=resumed._tours["lost"].Progress;
            check(pause.AtEnd && clock.Suspended && clock.blocked && clock.since==113u &&
                resumed._tours["lost"].RetryAt==21234 && !resumed._tours["other"].Progress.blocked,
                "A reload neither restarts the outage nor transfers a retry budget to another load");
            check(!clock.ObserveAccess(false, 113+262143, 262144) && clock.ObserveAccess(false,113+262144,262144),
                "A load still expires at its original deadline after reloading");
            var original=new BikeshareProbeSystem();
            original._tours.Add("new",new DistributionTour{Id="new",SourceEpoch="source",DestinationEpoch="receiver",Capacity=8,
                Assets=new List<string>{"a","b"},Index=1,State=0,LocalRound=true,CollectionArea=new Entity{Index=20,Version=3},
                AreaPosition=new float3{x=42,y=5,z=18},Locality=750,TripBudget=2500,FallbackDistance=1500,WaitMinutes=5.5,
                Night=true,ExtraBatches=1,PlannedStops=3,PlannedDistance=1240,DeliveryPending=true,PickupPlanning=true,WiderDelivery=true,PickupFailures=2,BatchTarget=8,WaitThreshold=5,PlanningStarted=123});
            original._collectionWaits.Restore("waiting",4.5,new[]{"c","d"});
            var data=new SaveWire();original.SerializeDistribution(data);
            var restored=new BikeshareProbeSystem();restored.DeserializeDistribution(data,7);var actual=restored._tours["new"];
            check(data.AtEnd&&actual.LocalRound&&actual.CollectionArea.Index==1020&&actual.AreaPosition.x==42,"Schema 7 restores the retained area using entity remapping");
            check(actual.TripBudget==2500&&actual.Locality==750&&actual.FallbackDistance==1500&&actual.WaitMinutes==5.5,"Schema 7 preserves tour limits and elapsed wait");
            check(actual.Night&&actual.ExtraBatches==1&&actual.PlannedStops==3&&actual.PlannedDistance==1240&&actual.PickupPlanning&&actual.DeliveryPending&&actual.WiderDelivery&&actual.PickupFailures==2,"Schema 7 resumes pending planning and failure state");
            check(actual.Assets.SequenceEqual(new[]{"a","b"})&&restored._collectionWaits.Groups.Single().Minutes==4.5,"Schema 7 keeps exact manifest and pending group age");
            restored._collectionWaits.Tick(500,true,true,1,5);check(restored._collectionWaits.Groups.Single().Minutes==4.5,"First clock sample after restore does not count offline time");
            original._tours["new"].TripBudget=float.NaN;data=new SaveWire();original.SerializeDistribution(data);
            var rejected=false;try{new BikeshareProbeSystem().DeserializeDistribution(data,7);}catch(InvalidOperationException){rejected=true;}
            check(rejected,"Malformed local distance cannot silently remove the saved route limit");
        }
    }
    internal sealed class SaveWire : IWriter,IReader
    {
        private readonly List<object> _values=new();private int _index;
        public bool AtEnd=>_index==_values.Count;
        public string Settings { get => (string)_values[0]; set => _values[0] = value; }
        public void Write<T>(T value)=>_values.Add(value!);
        public void Read<T>(out T value)
        {
            var raw=_values[_index++];
            if(raw is Entity entity&&entity.Index!=0)raw=new Entity{Index=entity.Index+1000,Version=entity.Version};
            value=(T)raw;
        }
    }
}

// Only boundary types are substituted. Production serialization code above is linked.
namespace Colossal.Serialization.Entities
{
    public interface IWriter{void Write<T>(T value);}
    public interface IReader{void Read<T>(out T value);}
}
namespace Unity.Entities { public struct Entity { public int Index,Version; } }
namespace Unity.Mathematics
{
    public struct float3 { public float x,y,z; }
    #pragma warning disable CS8981 // Match the production Unity boundary type.
    public static class math
    {
        public static bool isfinite(float value)=>float.IsFinite(value);
        public static bool isfinite(float3 value)=>isfinite(value.x)&&isfinite(value.y)&&isfinite(value.z);
        public static bool all(bool value)=>value;
    }
}
