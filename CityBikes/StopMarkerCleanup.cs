using System;
using System.Collections.Generic;
using System.Linq;
using Game.Common;
using Game.Routes;
using Unity.Collections;
using Unity.Entities;
using Transform = Game.Objects.Transform;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private EntityQuery _loadingMarkers, _recoveryMarkers, _areaMarkers, _costMarkers, _collectorTargets;
    private readonly StopMarkerSweep<Entity> _markerSweep = new StopMarkerSweep<Entity>();
    private readonly HashSet<Entity> _releasedStopMarkers = new HashSet<Entity>();
    private bool _markerCleanupFailed;
    private long _loadingReclaimed, _recoveryReclaimed, _areaReclaimed, _costReclaimed, _markerDeferred;

    private void InitializeStopCleanup()
    {
        _collectorTargets = GetEntityQuery(ComponentType.ReadOnly<CityBikesVan>(), ComponentType.ReadOnly<Target>(),
            ComponentType.Exclude<Deleted>());
        _areaMarkers = GetEntityQuery(ComponentType.ReadOnly<CityBikesCollectionArea>(),
            ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
        _costMarkers = GetEntityQuery(ComponentType.ReadOnly<CityBikesRouteEstimate>(),
            ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
        _loadingMarkers = GetEntityQuery(ComponentType.ReadOnly<CityBikesLoadingPoint>(),
            ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
        _recoveryMarkers = GetEntityQuery(ComponentType.ReadOnly<CityBikesRecoveryPoint>(),
            ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
    }

    private void ResetStopCleanup()
    {
        _markerSweep.Reset();
        _releasedStopMarkers.Clear();
        _markerCleanupFailed = false;
        _loadingReclaimed = _recoveryReclaimed = _areaReclaimed = _costReclaimed = _markerDeferred = 0;
    }

    // Snapshot versioned entity handles once. Removing entities reshuffles
    // their chunks, so a cursor into the current chunks could skip old markers.
    private void StartStopSweep(uint frame)
    {
        using var loading = _loadingMarkers.ToEntityArray(Allocator.TempJob);
        using var recovery = _recoveryMarkers.ToEntityArray(Allocator.TempJob);
        using var areas = _areaMarkers.ToEntityArray(Allocator.TempJob);
        using var costs = _costMarkers.ToEntityArray(Allocator.TempJob);
        var markers = new Entity[loading.Length + recovery.Length + areas.Length + costs.Length];
        if (costs.Length > 0) NativeArray<Entity>.Copy(costs, 0, markers, 0, costs.Length);
        if (recovery.Length > 0) NativeArray<Entity>.Copy(recovery, 0, markers, costs.Length, recovery.Length);
        if (areas.Length > 0) NativeArray<Entity>.Copy(areas, 0, markers, costs.Length + recovery.Length, areas.Length);
        if (loading.Length > 0) NativeArray<Entity>.Copy(loading, 0, markers, markers.Length - loading.Length, loading.Length);
        _markerSweep.Start(frame, markers);
    }

    internal void RecheckReleasedStop(Entity marker)
    {
        if (marker != Entity.Null) _releasedStopMarkers.Add(marker);
    }

    private void ProtectStopMarkers()
    {
        ProtectServiceKeepers();
        if (!_costMarkers.IsEmptyIgnoreFilter)
            World.GetExistingSystemManaged<DistributionVanSystem>()?.ProtectCostHelpers(_protectedKeepers);
        // A surviving native collector can still be targeting a point even if
        // its trip record was missing in a very old save.
        using var targets = _collectorTargets.ToComponentDataArray<Target>(Allocator.Temp);
        foreach (var target in targets) _protectedKeepers.Add(target.m_Target);
    }

    private StopMarkerKind DisposableStop(Entity marker)
    {
        var kind = StopMarkerKind.None;
        if (EntityManager.HasComponent<CityBikesLoadingPoint>(marker)) kind |= StopMarkerKind.Loading;
        if (EntityManager.HasComponent<CityBikesRecoveryPoint>(marker)) kind |= StopMarkerKind.Recovery;
        if (EntityManager.HasComponent<CityBikesCollectionArea>(marker)) kind |= StopMarkerKind.Area;
        if (EntityManager.HasComponent<CityBikesRouteEstimate>(marker)) kind |= StopMarkerKind.Estimate;
        bool request = kind == StopMarkerKind.Estimate && EntityManager.HasComponent<Game.Pathfind.PathOwner>(marker) &&
            EntityManager.HasComponent<Game.Pathfind.PathInformation>(marker) && EntityManager.HasBuffer<Game.Pathfind.PathElement>(marker);
        return StopMarkerPolicy.Disposable(_protectedKeepers.Contains(marker), kind,
            EntityManager.HasComponent<Transform>(marker), EntityManager.HasComponent<AccessLane>(marker),
            EntityManager.HasComponent<Simulate>(marker), EntityManager.GetComponentCount(marker), request)
            ? kind : StopMarkerKind.None;
    }

    private int UnclaimedMarkers(EntityQuery markers)
    {
        var count = markers.CalculateEntityCount();
        foreach (var keeper in _protectedKeepers)
            if (Live(keeper) && markers.Matches(keeper)) count--;
        return count;
    }

    private void TickStopCleanup(uint frame)
    {
        if (!_loadedForCleanup || _restoreOwnership || _markerCleanupFailed || (frame & 3) != 1) return;
        try
        {
            if (_markerSweep.Due(frame)) StartStopSweep(frame);
            bool revisit = _markerSweep.Remaining == 0;
            if (revisit && (_releasedStopMarkers.Count == 0 || (frame & 63) != 1)) return;
            // References can change between batches, including while a tour is
            // waiting for a replacement van or the player is saving the city.
            ProtectStopMarkers();
            var batch = revisit
                ? new ArraySegment<Entity>(_releasedStopMarkers.Take(StopMarkerPolicy.BatchSize).ToArray())
                : _markerSweep.Take(frame);
            using var retired = new NativeList<Entity>(batch.Count, Allocator.Temp);
            int loadingCount = 0, recoveryCount = 0, areaCount = 0, costCount = 0;
            for (int i = 0; i < batch.Count; i++)
            {
                var marker = batch.Array![batch.Offset + i];
                if (_protectedKeepers.Contains(marker)) continue;
                _releasedStopMarkers.Remove(marker);
                if (!Live(marker) || EntityManager.HasComponent<Game.Tools.Temp>(marker)) continue;
                var kind = DisposableStop(marker);
                if (kind == StopMarkerKind.None)
                {
                    if (++_markerDeferred == 1 && CityBikesDiagnostics.Enabled)
                    {
                        using var types = EntityManager.GetComponentTypes(marker, Allocator.Temp);
                        Mod.Log.Info("City Bikes retained an unfamiliar stop marker: " + string.Join(", ", types.ToArray()));
                    }
                    continue;
                }
                switch (kind)
                {
                    case StopMarkerKind.Recovery:
                        World.GetExistingSystemManaged<DistributionVanSystem>()?.ForgetRecoveryAccess(marker);
                        recoveryCount++;
                        break;
                    case StopMarkerKind.Loading: loadingCount++; break;
                    case StopMarkerKind.Area: areaCount++; break;
                    case StopMarkerKind.Estimate: costCount++; break;
                }
                retired.Add(marker);
            }
            if (retired.Length > 0) EntityManager.DestroyEntity(retired.AsArray());
            _loadingReclaimed += loadingCount;
            _recoveryReclaimed += recoveryCount;
            _areaReclaimed += areaCount;
            _costReclaimed += costCount;
        }
        catch (Exception error)
        {
            _markerCleanupFailed = true;
            _markerSweep.Reset();
            Mod.Log.Warn($"City Bikes stop cleanup paused for this city session: {error}");
        }
    }
}
