using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Unity.Mathematics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    // Keep the binary layout readable by earlier releases. The existing
    // settings JSON accepts optional fields. Never copy this per-tour data
    // into the user's external control file or use that file to start a clock.
    private string SavedDistributionJson()
    {
        // Unity's JSON writer omitted the derived record's array in a native
        // save. Build one flat settings object with explicit optional rows.
        var serializer = JsonSerializer.Create();
        var settings = JObject.FromObject(_distribution, serializer);
        var active = new JArray();
        foreach (var tour in _tours.Values)
        {
            var progress = tour.Progress;
            if (!progress.blocked && progress.failures == 0) continue;
            active.Add(new JObject
            {
                ["id"] = tour.Id,
                ["progress"] = new JObject
                {
                    ["blocked"] = progress.blocked,
                    ["since"] = progress.since,
                    ["failures"] = progress.failures
                }
            });
        }
        if (active.Count > 0) settings["recovery"] = active;
        // A waiting credit has already left the rented/offer bucket. Retain its
        // original category by loan ID so a reload cannot relabel it as "other".
        var held = new JObject();
        var checks = new JObject();
        foreach (var item in _providerLeases)
        {
            var lease = item.Value;
            if (lease.ServiceState == 6 && KnownRecoveryKind(lease.RecoveryKind))
                held[item.Key] = lease.RecoveryKind;
            if (lease.ParkingCheck != InterruptedParking.None && IsActiveRide(lease))
                checks[item.Key] = lease.ParkingCheck.ToString();
        }
        if (checks.HasValues) settings["parkingChecks"] = checks;
        if (held.HasValues) settings["heldRecoveryKinds"] = held;
        return settings.ToString(Formatting.None);
    }

    private static bool KnownRecoveryKind(string? kind) =>
        kind is "activeRental" or "withdrawnOffer" or "uncollectedOffer" or "unfinishedLoading";

    private void SerializeDistribution<TWriter>(TWriter w) where TWriter:IWriter
    {
        w.Write(SavedDistributionJson()); w.Write(_reliefStations.Count);
        foreach (var id in _reliefStations) w.Write(id);
        w.Write(_tours.Count);
        foreach(var t in _tours.Values)
        {
            w.Write(t.Id);w.Write(t.SourceEpoch);w.Write(t.DestinationEpoch);w.Write(t.Reason);w.Write(t.State);w.Write(t.Index);w.Write(t.Retries);w.Write(t.RetryAt);w.Write(t.Recovery);w.Write(t.RecoveryPosition);w.Write(t.RecoveryPositionKnown);
            w.Write(t.Capacity);w.Write(t.Heavy);
            w.Write(t.Assets.Count);foreach(var a in t.Assets)w.Write(a);
            w.Write(t.LocalRound);w.Write(t.CollectionArea);w.Write(t.AreaPosition);w.Write(t.Locality);w.Write(t.TripBudget);w.Write(t.FallbackDistance);
            w.Write((float)t.WaitMinutes);w.Write(t.Night);w.Write(t.ExtraBatches);w.Write(t.PlannedStops);w.Write(t.PlannedDistance);
            w.Write(t.DeliveryPending);w.Write(t.WiderDelivery);w.Write(t.PickupPlanning);w.Write(t.PickupFailures);w.Write(t.BatchTarget);w.Write(t.WaitThreshold);
        }
        w.Write(_collectionWaits.Groups.Count);
        foreach(var group in _collectionWaits.Groups)
        {w.Write(group.Id);w.Write((float)group.Minutes);w.Write(group.Members.Count);foreach(var member in group.Members)w.Write(member);}
    }
    private void DeserializeDistribution<TReader>(TReader r, int schema) where TReader:IReader
    {
        _tours.Clear();
        _collectionWaits.Reset();
        r.Read(out string settings);
        var saved = JObject.Parse(settings);
        var serializer = JsonSerializer.Create();
        _distribution = saved.ToObject<DistributionSettings>(serializer)
            ?? throw new InvalidOperationException("Missing saved distribution settings");
        if(schema<7)_distribution.SetLocalDefaults();
        if(!_distribution.Valid())throw new InvalidOperationException("Invalid saved service settings");
        _reliefStations.Clear();
        if (schema >= 2)
        {
            r.Read(out int reliefCount); CheckCount(reliefCount);
            for (var i = 0; i < reliefCount; i++) { r.Read(out string id); _reliefStations.Add(id); }
        }
        r.Read(out int count);CheckCount(count);
        for(var n=0;n<count;n++)
        {
            var t=new DistributionTour();r.Read(out t.Id);r.Read(out t.SourceEpoch);r.Read(out t.DestinationEpoch);r.Read(out t.Reason);r.Read(out t.State);r.Read(out t.Index);r.Read(out t.Retries);r.Read(out t.RetryAt);r.Read(out t.Recovery);
            if(schema>=4){r.Read(out t.RecoveryPosition);r.Read(out t.RecoveryPositionKnown);}
            if(schema>=6){r.Read(out t.Capacity);r.Read(out t.Heavy);}else t.Capacity=DistributionPolicy.VanCapacity;
            if (t.Capacity < 1 || t.Capacity > 200 ||
                t.Heavy && t.Capacity != 90 && t.Capacity != DistributionPolicy.TruckCapacity && t.Capacity != 200)
                throw new InvalidOperationException("Invalid saved collector capacity");
            // The van size is fixed. A larger legacy load can finish its trip.
            if (!t.Heavy) t.Capacity = Math.Max(t.Capacity, DistributionPolicy.VanCapacity);
            t.ExtraBatches=2; // Existing saved tours deliver their manifest without expanding it.
            r.Read(out int assets);CheckCount(assets);for(var i=0;i<assets;i++){r.Read(out string id);t.Assets.Add(id);}
            if(schema>=7)
            {
                r.Read(out t.LocalRound);r.Read(out t.CollectionArea);r.Read(out t.AreaPosition);r.Read(out t.Locality);r.Read(out t.TripBudget);r.Read(out t.FallbackDistance);
                r.Read(out float waited);t.WaitMinutes=waited;r.Read(out t.Night);r.Read(out t.ExtraBatches);r.Read(out t.PlannedStops);r.Read(out t.PlannedDistance);
                r.Read(out t.DeliveryPending);r.Read(out t.WiderDelivery);r.Read(out t.PickupPlanning);r.Read(out t.PickupFailures);r.Read(out t.BatchTarget);r.Read(out t.WaitThreshold);
                if(t.LocalRound&&(t.BatchTarget<1||t.BatchTarget>50||!math.isfinite(t.WaitThreshold)||t.WaitThreshold<0||t.WaitThreshold>60||!math.all(math.isfinite(t.AreaPosition))||!math.isfinite(t.Locality)||t.Locality<100||t.Locality>5000||
                    !math.isfinite(t.TripBudget)||t.TripBudget<500||t.TripBudget>20000||!math.isfinite(t.FallbackDistance)||t.FallbackDistance<100||t.FallbackDistance>5000)||
                    !math.isfinite(waited)||waited<0||waited>1440||t.Index<0||t.Index>assets||t.ExtraBatches<0||t.ExtraBatches>2)
                    throw new InvalidOperationException("Invalid saved local collection state");
            }
            _tours.Add(t.Id,t);
        }
        if(schema>=7)
        {
            r.Read(out int waits);if(waits<0||waits>128)throw new InvalidOperationException("Invalid saved collection wait count");
            for(var n=0;n<waits;n++)
            {
                r.Read(out string id);r.Read(out float minutes);r.Read(out int members);CheckCount(members);
                var ids=new List<string>();for(var i=0;i<members;i++){r.Read(out string member);ids.Add(member);}
                _collectionWaits.Restore(id,minutes,ids);
            }
        }
        if (schema >= 9 && saved.TryGetValue("recovery", out var recovery))
        {
            if (!(recovery is JArray rows) || rows.Count > _tours.Count)
                throw new InvalidOperationException("Invalid saved recovery count");
            var seen = new HashSet<string>();
            foreach (var row in rows)
            {
                var id = (string?)row["id"];
                var data = row["progress"];
                if (string.IsNullOrEmpty(id) || !seen.Add(id!) || !_tours.TryGetValue(id!, out var tour) ||
                    data?["blocked"]?.Type != JTokenType.Boolean || data["since"]?.Type != JTokenType.Integer ||
                    data["failures"]?.Type != JTokenType.Integer)
                    throw new InvalidOperationException("Invalid saved recovery record");
                int failures = (int)data["failures"]!;
                if (failures < 0 || failures > RecoveryProgress.FailureLimit)
                    throw new InvalidOperationException("Invalid saved recovery failure count");
                tour.Progress = new RecoveryProgress
                {
                    blocked = (bool)data["blocked"]!, since = (uint)data["since"]!, failures = failures
                };
            }
        }
        // Diagnostic metadata must never create a loan, change a balance or
        // prevent a city with absent or unrecognized categories from loading.
        if (schema >= 9 && saved["heldRecoveryKinds"] is JObject held)
            foreach (var item in held.Properties())
                if (item.Value.Type == JTokenType.String && KnownRecoveryKind((string?)item.Value) &&
                    _providerLeases.TryGetValue(item.Name, out var lease) && lease.ServiceState == 6)
                    lease.RecoveryKind = (string)item.Value!;
        // A save can split native rack correction from the next service tick.
        // Resume observation only. Ownership, capacity and actual parking still
        // have to be verified in the restored world before any handoff.
        if (schema >= 9 && saved["parkingChecks"] is JObject checks)
            foreach (var item in checks.Properties())
                if (item.Value.Type == JTokenType.String && _providerLeases.TryGetValue(item.Name, out var pending))
                    pending.ParkingCheck = InterruptedRentalPolicy.RestoreCheck((string?)item.Value, IsActiveRide(pending));
        _distributionRestored=true;
    }
}
