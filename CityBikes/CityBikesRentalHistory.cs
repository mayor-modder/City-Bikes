using System;
using Colossal.Serialization.Entities;
using Game.Common;
using UnityEngine;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private readonly BikeshareRentalHistory _rentalHistory = new BikeshareRentalHistory();
    private uint _rentalHistoryFrame;

    internal long RentalHistoryRevision => _rentalHistory.Revision;
    internal RentalHistoryView GetRentalHistory() => _rentalHistory.Read();

    private void TickRentalHistory(uint frame)
    {
        if (!_rentalHistory.Started)
        {
            // Align the first bucket with the local clock. Thereafter only elapsed
            // simulation frames advance history, including across save and reload.
            var start = TimeData.GetSingleton(_economyTimeData);
            var tick = Math.Max(0L, (long)frame - start.m_FirstFrame) +
                Mathf.RoundToInt(start.TimeOffset * BikeshareRentalHistory.TicksPerDay);
            _rentalHistory.Observe(tick);
        }
        else
        {
            var elapsed = unchecked(frame - _rentalHistoryFrame);
            if (elapsed <= int.MaxValue)
                _rentalHistory.Observe(_rentalHistory.CurrentTick + elapsed);
        }
        _rentalHistoryFrame = frame;
    }

    private void ResetRentalHistory()
    {
        _rentalHistory.Reset();
        _rentalHistoryFrame = 0;
    }

    private void SerializeRentalHistory<TWriter>(TWriter writer) where TWriter : IWriter
    {
        var saved = _rentalHistory.Snapshot();
        writer.Write(saved.StartTick);
        writer.Write(saved.CurrentTick);
        writer.Write(_rentalHistoryFrame);
        writer.Write(saved.Buckets.Length);
        foreach (var bucket in saved.Buckets)
        {
            writer.Write(bucket.Hour);
            writer.Write(bucket.Pickups);
            writer.Write(bucket.Revenue);
        }
    }

    private void DeserializeRentalHistory<TReader>(TReader reader) where TReader : IReader
    {
        reader.Read(out long startTick);
        reader.Read(out long currentTick);
        reader.Read(out uint lastFrame);
        reader.Read(out int bucketCount);
        if (bucketCount < 0 || bucketCount > RentalHistorySnapshot.MaxBuckets)
            throw new InvalidOperationException("Invalid saved City Bikes rental history size.");

        var buckets = new RentalHistoryBucket[bucketCount];
        for (var i = 0; i < bucketCount; i++)
        {
            reader.Read(out long hour);
            reader.Read(out long pickups);
            reader.Read(out long revenue);
            buckets[i] = new RentalHistoryBucket(hour, pickups, revenue);
        }
        _rentalHistory.Restore(new RentalHistorySnapshot(startTick, currentTick, buckets));
        _rentalHistoryFrame = lastFrame;
    }
}
