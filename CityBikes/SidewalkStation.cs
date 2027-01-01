using System;
using System.Collections.Generic;
using Colossal.Localization;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.SceneFlow;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using GeometryFlags = Game.Objects.GeometryFlags;
using Transform = Game.Objects.Transform;

namespace Bikeshareprototype;

// The local +Z axis points toward the road. One run of real parking slots,
// with the same origin and direction for rendering and native pickups.
internal static class SidewalkStation
{
    // All three prefabs use the same lane type and private-bike exclusion.
    internal const string LaneName = "CityBikes_SidewalkLane05";
    internal static readonly float3 Clearance = new float3(SidewalkLayout.Pitch, 1.05f, 1.4f);
    internal static readonly float3 KioskSize = new float3(.746f, 2.02f, .315f);
    internal static readonly float3 DockSize = new float3(.192f, .696f, .305f);
    internal static readonly float3 KioskOffset = new float3(0, 0, .19f);
    private static readonly float Radians = math.radians(SidewalkLayout.Angle);
    internal static readonly float3 Forward = new float3(-math.cos(Radians), 0, math.sin(Radians));
    internal static readonly float3 DockOffset = new float3(0, 0, SidewalkLayout.LaneZ) + .82f * Forward;
    internal static readonly quaternion Facing = quaternion.LookRotationSafe(Forward, math.up());
    // The placement tool identifies replacements by intersecting the world-aligned
    // root bounds. A row-length box can reach a station on the opposite sidewalk.
    // Only the centre post is the root. Each dock and kiosk has its own bounds.
    internal static float3 Size(this SidewalkLayout layout) =>
        new float3(SidewalkLayout.Pitch, layout.PolesAfter.Length == 0 ? 2.02f : 5.31f, Clearance.z);
    internal static float3 Kiosk(this SidewalkLayout layout) => layout.Section(0) + KioskOffset;
    internal static float3 Slot(this SidewalkLayout layout, int i) => new float3(layout.SlotX(i), 0, SidewalkLayout.LaneZ);
    internal static float3 Section(this SidewalkLayout layout, int i) =>
        new float3(i == 0 ? layout.KioskX : layout.SlotX(i - 1), 0, 0);
    internal static float3 Pole(this SidewalkLayout layout, int after) =>
        after == SidewalkLayout.KioskMount ? layout.Kiosk() :
            (layout.Slot(after - 1) + layout.Slot(after)) * .5f + .82f * Forward;

    internal static SidewalkLayout? Layout(EntityManager em, Entity entity, FixedList32Bytes<Entity> prefabs)
    {
        if (entity == Entity.Null || !em.HasComponent<PrefabRef>(entity)) return null;
        var prefab = em.GetComponentData<PrefabRef>(entity).m_Prefab;
        if (prefab == Entity.Null) return null;
        for (int i = 0; i < prefabs.Length; i++)
            if (prefab == prefabs[i]) return SidewalkLayout.All[i];
        return null;
    }

    internal static bool Matches(EntityManager em, Entity entity, Entity prefab) =>
        prefab != Entity.Null && entity != Entity.Null && em.HasComponent<PrefabRef>(entity) &&
        em.GetComponentData<PrefabRef>(entity).m_Prefab == prefab;
}

public partial class BikeshareStationPrefabSystem
{
    private EntityQuery _streetObjects;
    private readonly StaticObjectPrefab?[] _sidewalks = new StaticObjectPrefab?[SidewalkLayout.All.Length];
    private StaticObjectPrefab? _obstacle, _kiosk;
    private NetLanePrefab? _dockLane;
    private int _streetCount = -1;
    private float _nextSelectionAttempt;
    internal FixedList32Bytes<Entity> SidewalkPrefabs()
    {
        var result = new FixedList32Bytes<Entity>();
        foreach (var station in _sidewalks)
            result.Add(station != null && _prefabs.TryGetEntity(station, out var e) ? e : Entity.Null);
        return result;
    }
    internal Entity DockLanePrefab => _dockLane != null && _prefabs.TryGetEntity(_dockLane, out var e) ? e : Entity.Null;
    internal Entity ObstaclePrefab => _obstacle != null && _prefabs.TryGetEntity(_obstacle, out var e) ? e : Entity.Null;
    internal Entity KioskPrefab => _kiosk != null && _prefabs.TryGetEntity(_kiosk, out var e) ? e : Entity.Null;

    // Attach the outline to each moving section. A row of meshes on the
    // root would still draw a straight line through traffic on bends.
    private ObjectMeshInfo[] SelectionMeshes(bool kiosk, float x = 0)
    {
        return new[] { new ObjectMeshInfo {
            m_Mesh = kiosk ? _kioskShape : _dockShape, m_RequireState = Game.Objects.ObjectState.Outline,
            m_Rotation = kiosk ? quaternion.identity : SidewalkStation.Facing,
            m_Position = kiosk ? SidewalkStation.KioskOffset : new float3(x, 0, 0) + SidewalkStation.DockOffset
        } };
    }

    private StaticObjectPrefab ClearanceObject(string name, bool kiosk)
    {
        var obstacle = ScriptableObject.CreateInstance<StaticObjectPrefab>();
        obstacle.name = name;
        obstacle.m_Meshes = SelectionMeshes(kiosk);
        var volume = obstacle.AddComponent<CollisionVolume>();
        volume.m_Size = SidewalkStation.Clearance;
        volume.m_Circular = false;
        volume.m_PedestrianAvoidance = true;
        return obstacle;
    }

    private void RegisterSidewalk()
    {
        if (_dockLane != null || UnityEngine.Time.unscaledTime < _nextSelectionAttempt) return;
        var count = _streetObjects.CalculateEntityCount();
        if (count == _streetCount) return;
        _streetCount = count;
        using var entries = _streetObjects.ToEntityArray(Allocator.Temp);
        foreach (var entity in entries)
        {
            if (!_prefabs.TryGetPrefab<StaticObjectPrefab>(entity, out var rack) || !rack.isBuiltin || rack.name != "BicycleStop02") continue;
            var source = rack.GetComponent<ObjectSubLanes>()?.m_SubLanes;
            if (source == null || source.Length != 1 || source[0].m_LanePrefab == null) continue;
            try
            {
                if (!PrepareSelection())
                {
                    // The object count need not change when a material loads.
                    _streetCount = -1;
                    _nextSelectionAttempt = UnityEngine.Time.unscaledTime + 1;
                    return;
                }
            }
            catch (Exception ex)
            {
                Mod.Log.Warn("Could not register sidewalk station outlines: " + ex);
                return;
            }
            var lane = (NetLanePrefab)source[0].m_LanePrefab.Clone(SidewalkStation.LaneName);
            lane.Remove<ObsoleteIdentifiers>();
            var parking = lane.GetComponent<Game.Prefabs.ParkingLane>();
            if (parking == null || parking.m_RoadType != RoadTypes.Bicycle) continue;
            parking.m_SlotAngle = SidewalkLayout.Angle;
            parking.m_SlotSize = new float2(SidewalkLayout.Pitch * math.sin(math.radians(SidewalkLayout.Angle)), 2f);

            // Separate short obstacles keep pedestrian avoidance local to each dock.
            var obstacle = ClearanceObject("CityBikes_SidewalkClearance",false);
            var kiosk = ClearanceObject("CityBikes_SidewalkKiosk",true);
            if (!_prefabs.AddPrefab(lane) || !_prefabs.AddPrefab(obstacle) || !_prefabs.AddPrefab(kiosk))
            {
                Mod.Log.Warn("Could not register sidewalk parking components.");
                return;
            }
            _dockLane = lane;
            _obstacle = obstacle;
            _kiosk = kiosk;
            var street = SidewalkLighting.CreateLight(_prefabs, true);
            var dock = SidewalkLighting.CreateLight(_prefabs, false);
            for (int i = 0; i < SidewalkLayout.All.Length; i++)
            {
                var layout = SidewalkLayout.All[i];
                var station = CreateSidewalkStation(rack, layout, lane, obstacle, i);
                if (layout.PolesAfter.Length > 0)
                {
                    if (street == null || dock == null) continue;
                    SidewalkLighting.AddLights(station, layout, street, dock);
                }
                if (!_prefabs.AddPrefab(station))
                {
                    Mod.Log.Warn("Could not register " + layout.Name);
                    continue;
                }
                _sidewalks[i] = station;
                RegisterSidewalkLabels(layout);
                Mod.Log.Info($"Registered {layout.Count}-space sidewalk station. Light poles: {layout.PolesAfter.Length}.");
            }
            return;
        }
    }

    private StaticObjectPrefab CreateSidewalkStation(StaticObjectPrefab rack, SidewalkLayout layout,
        NetLanePrefab lane, StaticObjectPrefab obstacle, int index)
    {
        var station = (StaticObjectPrefab)rack.Clone(layout.Name);
        station.Remove<ObsoleteIdentifiers>();
        // Keep the root's mesh anchor for the lane. Only the fitted children
        // should be picked and outlined in game, including on bends.
        station.m_Meshes = SelectionMeshes(false,layout.SlotX(layout.Count / 2));
        station.m_Meshes[0].m_IsPlaceholder = true;
        station.m_Circular = false;
        var collision = station.AddComponent<CollisionVolume>();
        collision.m_Size = layout.Size();
        collision.m_Circular = false;
        collision.m_VehicleAvoidance = collision.m_PedestrianAvoidance = collision.m_OccupyZone = false;
        var parts = new ObjectSubObjectInfo[1 + layout.Count];
        for (var i = 0; i < parts.Length; i++)
            parts[i] = new ObjectSubObjectInfo { m_Object = i == 0 ? _kiosk : obstacle,
                m_Position = layout.Section(i), m_ParentMesh = -1 };
        station.GetComponent<ObjectSubObjects>().m_SubObjects = parts;

        var start = layout.Slot(layout.Count - 1) + new float3(SidewalkLayout.Pitch / 2f, 0, 0);
        var end = layout.Slot(0) - new float3(SidewalkLayout.Pitch / 2f, 0, 0);
        station.GetComponent<ObjectSubLanes>().m_SubLanes = new[] { new ObjectSubLaneInfo {
            // Both ends belong to the station. Free ends are periodically
            // pulled down to the terrain beneath the sidewalk by the game.
            m_LanePrefab = lane, m_NodeIndex = new int2(0,1), m_ParentMesh = new int2(0),
            m_BezierCurve = new Bezier4x3(start, math.lerp(start,end,1f/3), math.lerp(start,end,2f/3), end) } };
        var ui = station.GetComponent<UIObject>();
        ui.m_Icon = "coui://citybikes/" + layout.Icon;
        ui.m_Priority = 3997 + index;
        var placeable = station.GetComponent<PlaceableObject>();
        if (placeable != null) placeable.m_ConstructionCost *= (uint)(layout.Count / 5);
        return station;
    }

    private static void RegisterSidewalkLabels(SidewalkLayout layout)
    {
        var localization = GameManager.instance.localizationManager;
        var count = layout.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var locale in localization.GetSupportedLocales())
            localization.AddSource(locale, new MemorySource(new Dictionary<string,string> {
                [$"Assets.NAME[{layout.Name}]"] = CityBikesLocale.Text(locale, "station.Sidewalk",
                    "City Bikes - Sidewalk Station") + " (" + count + ")",
                [$"Assets.DESCRIPTION[{layout.Name}]"] = CityBikesLocale.Text(locale, "station.SidewalkDescription",
                    "A bike and scooter rental station on the sidewalk.") + "\n" +
                    CityBikesLocale.Text(locale, "station.Capacity", "Capacity: {capacity} vehicles").Replace("{capacity}", count)
            }));
    }
}

// Match the root and each fitted section to their own collision volume.
public sealed partial class SidewalkBoundsSystem : GameSystemBase
{
    protected override void OnUpdate()
    {
        var catalog = World.GetExistingSystemManaged<BikeshareStationPrefabSystem>();
        if (catalog == null) return;
        var prefabs = catalog.SidewalkPrefabs();
        for (int i = 0; i < prefabs.Length; i++)
            SetBounds(prefabs[i], SidewalkLayout.All[i].Size());
        // Keep pedestrian and placement collision sizes intact. The pick ray
        // also needs to reach the front of the angled dock and the upper sign.
        var dock = SidewalkStation.DockOffset;
        var halfWidth = math.dot(math.abs(SidewalkStation.Forward.zx), SidewalkStation.DockSize.xz) * .5f;
        SetBounds(catalog.ObstaclePrefab, SidewalkStation.Clearance, dock.x - halfWidth);
        SetBounds(catalog.KioskPrefab, SidewalkStation.Clearance, top: SidewalkStation.KioskSize.y);
    }

    private void SetBounds(Entity prefab, float3 size, float left = 0, float top = 0)
    {
        if (prefab == Entity.Null || !EntityManager.HasComponent<ObjectGeometryData>(prefab)) return;
        var geometry = EntityManager.GetComponentData<ObjectGeometryData>(prefab);
        const GeometryFlags required = GeometryFlags.Physical | GeometryFlags.HasCollisionVolume;
        const GeometryFlags excluded = GeometryFlags.WalkThrough | GeometryFlags.OccupyZone |
            GeometryFlags.Circular | GeometryFlags.Overridable;
        var extent = size * new float3(.5f, 0, .5f);
        var bounds = new Bounds3(-extent, size - extent);
        bounds.min.x = math.min(bounds.min.x,left);
        bounds.max.y = math.max(bounds.max.y,top);
        if (math.all(geometry.m_Size == size) && math.all(geometry.m_Bounds.min == bounds.min) &&
            math.all(geometry.m_Bounds.max == bounds.max) && (geometry.m_Flags & (required | excluded)) == required) return;
        geometry.m_Bounds = bounds;
        geometry.m_Size = size;
        geometry.m_Pivot = new float3(0, size.y * .35f, 0);
        geometry.m_Flags = (geometry.m_Flags | required) & ~excluded;
        EntityManager.SetComponentData(prefab, geometry);
    }
}
