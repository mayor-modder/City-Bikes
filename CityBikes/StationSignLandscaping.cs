using System;
using System.Collections.Generic;
using Game.Common;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Transform = Game.Objects.Transform;

namespace Bikeshareprototype;

public partial class CityBikesBrandingSystem
{
    private readonly Dictionary<Entity, (Vector3 Position, Quaternion Rotation)> _signOffsets = new();
    private readonly List<SignWalkingArea> _signWalks = new();
    private readonly List<SignObstacle> _signObstacles = new();
    private readonly HashSet<Entity> _signVisited = new();
    private readonly Stack<(Entity Entity, int Depth)> _signPending = new();
    private readonly Dictionary<Entity, bool> _hedgeLanes = new();

    private void RefreshSignOffset(Entity building, Entity prefab, GameObject sign, StationSignPose layout)
    {
        if (layout.WallMounted)
        {
            _signOffsets[building] = (new Vector3(layout.X, layout.WallCenter, layout.Z), Quaternion.identity);
            return;
        }

        var lot = EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize;
        var transform = EntityManager.GetComponentData<Transform>(building);
        var front = Game.Buildings.BuildingUtils.CalculateFrontPosition(transform, lot.y);
        var inverse = math.inverse(transform.m_Rotation);
        var scale = _control.signHeight / (_signMax.y - _signMin.y);
        var halfWidth = math.max(math.abs(_signMin.x), math.abs(_signMax.x)) * scale;
        var halfDepth = math.max(math.abs(_signMin.z), math.abs(_signMax.z)) * scale;
        var pose = layout;
        var clear = ReadSignObstacles(building, front, inverse) &&
            StationSignPlacement.TryStand(layout, _control.signSideOffset, _control.signFrontOffset,
                lot.x * 4, lot.y * 8, halfWidth, halfDepth, _signObstacles, _signWalks, out pose);
        _signOffsets[building] = (new Vector3(pose.X, 0, pose.Z), Quaternion.Euler(0, pose.Yaw, 0));
        if (sign.activeSelf != clear) sign.SetActive(clear);
    }

    // Run only on the existing branding refresh. All measurements are in the
    // building's own frame, so rotating a station rotates the whole layout.
    private bool ReadSignObstacles(Entity building, float3 front, quaternion inverse)
    {
        var walkIndex = 0;
        _signObstacles.Clear();
        _signVisited.Clear();
        _signPending.Clear();
        _signPending.Push((building, 0));
        while (_signPending.Count != 0)
        {
            var (entity, depth) = _signPending.Pop();
            if (!EntityManager.Exists(entity) || !_signVisited.Add(entity) ||
                EntityManager.HasComponent<Deleted>(entity)) continue;
            if (_signVisited.Count > 1024 || depth > 8) return false;
            if (entity != building && EntityManager.HasComponent<PrefabRef>(entity) &&
                EntityManager.HasComponent<Transform>(entity))
            {
                var reference = EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab;
                if (EntityManager.HasComponent<ObjectGeometryData>(reference))
                {
                    var bounds = EntityManager.GetComponentData<ObjectGeometryData>(reference).m_Bounds;
                    var child = EntityManager.GetComponentData<Transform>(entity);
                    var min = new float3(float.PositiveInfinity);
                    var max = new float3(float.NegativeInfinity);
                    for (var corner = 0; corner < 8; corner++)
                    {
                        var point = new float3((corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                            (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                            (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
                        var local = math.mul(inverse, child.m_Position + math.mul(child.m_Rotation, point) - front);
                        min = math.min(min, local);
                        max = math.max(max, local);
                    }
                    if (min.y <= _control.signHeight && max.y >= -0.1f)
                        _signObstacles.Add(new SignObstacle(min.x, min.z, max.x, max.z));
                }
            }

            if (EntityManager.HasBuffer<Game.Areas.SubArea>(entity))
            {
                foreach (var child in EntityManager.GetBuffer<Game.Areas.SubArea>(entity, true))
                {
                    var area = child.m_Area;
                    if (!EntityManager.HasComponent<Game.Areas.Navigation>(area) ||
                        EntityManager.HasComponent<Deleted>(area)) continue;
                    if (!EntityManager.HasBuffer<Game.Areas.Node>(area)) return false;
                    if (walkIndex == _signWalks.Count) _signWalks.Add(new SignWalkingArea());
                    var points = _signWalks[walkIndex++].Points;
                    points.Clear();
                    foreach (var node in EntityManager.GetBuffer<Game.Areas.Node>(area, true))
                    {
                        var local = math.mul(inverse, node.m_Position - front);
                        points.Add((local.x, local.z));
                    }
                }
            }
            if (EntityManager.HasBuffer<Game.Objects.SubObject>(entity))
                foreach (var child in EntityManager.GetBuffer<Game.Objects.SubObject>(entity, true))
                    _signPending.Push((child.m_SubObject, depth + 1));
            if (EntityManager.HasBuffer<Game.Net.SubLane>(entity))
                foreach (var child in EntityManager.GetBuffer<Game.Net.SubLane>(entity, true))
                    if (!ReadSignLane(child.m_SubLane, front, inverse)) return false;
        }
        if (walkIndex < _signWalks.Count) _signWalks.RemoveRange(walkIndex, _signWalks.Count - walkIndex);
        return true;
    }

    // The hubs use hedge lanes. Their entire centre curve and width matter,
    // including the ends, even though there is no individual hedge prop.
    private bool ReadSignLane(Entity lane, float3 front, quaternion inverse)
    {
        if (!EntityManager.Exists(lane) || EntityManager.HasComponent<Deleted>(lane) ||
            !EntityManager.HasComponent<PrefabRef>(lane)) return true;
        var prefab = EntityManager.GetComponentData<PrefabRef>(lane).m_Prefab;
        if (!EntityManager.HasComponent<Game.Net.ParkingLane>(lane))
        {
            if (!_hedgeLanes.TryGetValue(prefab, out var hedge))
            {
                var model = OptionalPrefabLookup.Resolve(
                    () => _prefabs.TryGetPrefab<PrefabBase>(prefab, out var candidate) ? candidate : null);
                if (model == null) return false;
                hedge = model.name.IndexOf("hedge", StringComparison.OrdinalIgnoreCase) >= 0;
                _hedgeLanes[prefab] = hedge;
            }
            if (!hedge) return true;
        }
        if (!EntityManager.HasComponent<Game.Net.Curve>(lane) ||
            !EntityManager.HasComponent<NetLaneData>(prefab)) return false;
        var curve = EntityManager.GetComponentData<Game.Net.Curve>(lane).m_Bezier;
        var radius = EntityManager.GetComponentData<NetLaneData>(prefab).m_Width * 0.5f;
        if (!math.isfinite(radius) || radius < 0) return false;
        var a = math.mul(inverse, curve.a - front).xz;
        var b = math.mul(inverse, curve.b - front).xz;
        var c = math.mul(inverse, curve.c - front).xz;
        var d = math.mul(inverse, curve.d - front).xz;
        var min = math.min(math.min(a, b), math.min(c, d)) - radius;
        var max = math.max(math.max(a, b), math.max(c, d)) + radius;
        _signObstacles.Add(new SignObstacle(min.x, min.y, max.x, max.y));
        return true;
    }
}
