using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Prefabs.Effects;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Bikeshareprototype;

internal static class SidewalkLighting
{
    // Local +Z points toward traffic. The optics sit just below the two lenses.
    internal static readonly float3 StreetHead = new float3(0, 5.21f, 1.68f);
    internal static readonly float3 DockHead = new float3(0, 3.24f, -.84f);
    // The low arm on the end kiosk points along the row, toward the first bike.
    internal static readonly quaternion KioskArm = quaternion.RotateY(-math.PI * .5f);

    // Native effects share the game's light budget, distance culling and object lifetime.
    internal static EffectPrefab? CreateLight(PrefabSystem prefabs, bool street)
    {
        var effect = ScriptableObject.CreateInstance<EffectPrefab>();
        effect.name = street ? "CityBikes_RoadLight" : "CityBikes_DockLight";
        // The station's selection mesh is one small post. Let the game
        // cull each lamp by its own range so turning away from that post
        // doesn't switch off a whole row of visible lights.
        effect.m_DisableDistanceCulling = true;
        effect.m_Conditions.m_ForbiddenFlags = EffectConditionFlags.LightsOff;
        var light = effect.AddComponent<LightEffect>();
        light.m_Type = Game.Rendering.LightType.Spot;
        light.m_SpotShape = Game.Rendering.SpotLightShape.Cone;
        light.m_SpotAngle = street ? 135f : 145f;
        light.m_InnerSpotPercentage = 62f;
        light.m_Range = street ? 15f : 10f;
        light.m_LightUnit = Game.Rendering.LightUnit.Candela;
        light.m_Intensity = street ? 510f : 165f;
        light.m_LightIntensity = new LightIntensity { m_LightUnit = light.m_LightUnit, m_Intensity = light.m_Intensity };
        light.m_Color = UnityEngine.Color.white;
        light.m_ColorTemperature = street ? 4150 : 3600;
        light.m_UseColorTemperature = true;
        light.m_UseVolumetric = false;
        if (prefabs.AddPrefab(effect)) return effect;
        Mod.Log.Warn("Could not register " + effect.name);
        return null;
    }

    internal static void AddLights(StaticObjectPrefab station, SidewalkLayout layout,
        EffectPrefab street, EffectPrefab dock)
    {
        station.AddOrGetComponent<StreetLightObject>();
        var source = station.AddOrGetComponent<EffectSource>();
        source.m_Effects = new List<EffectSource.EffectSettings>();
        foreach (int after in layout.PolesAfter)
        {
            var pole = layout.Pole(after);
            Add(street, pole + StreetHead, new float3(0, -1, .31f));
            if (after == SidewalkLayout.KioskMount)
                Add(dock, pole + math.mul(KioskArm, DockHead), new float3(.68f, -1, 0));
            else
                Add(dock, pole + DockHead, new float3(0, -1, -.14f));
        }

        void Add(EffectPrefab effect, float3 head, float3 direction)
        {
            source.m_Effects.Add(new EffectSource.EffectSettings {
                m_Effect = effect, m_ParentMesh = -1,
                m_PositionOffset = head - new float3(0, .105f, 0),
                m_Rotation = quaternion.LookRotationSafe(direction, new float3(0, 0, 1))
            });
        }
    }
}

// Roadside attachments need the same power and dusk switch as the road's own
// lights. The game normally updates only the road's direct subobjects.
public sealed partial class SidewalkLightingSystem : GameSystemBase
{
    private EntityQuery _lights;
    public override int GetUpdateInterval(SystemUpdatePhase phase) => 16;

    protected override void OnCreate()
    {
        base.OnCreate();
        _lights = GetEntityQuery(ComponentType.ReadOnly<Game.Objects.NetObject>(), ComponentType.ReadOnly<Attached>(),
            ComponentType.ReadOnly<StreetLight>(), ComponentType.ReadOnly<PrefabRef>(),
            ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
        RequireForUpdate(_lights);
    }

    protected override void OnUpdate()
    {
        var prefabs = World.GetOrCreateSystemManaged<BikeshareStationPrefabSystem>().SidewalkPrefabs();
        using var stations = _lights.ToEntityArray(Allocator.Temp);
        foreach (var entity in stations)
        {
            if (SidewalkStation.Layout(EntityManager, entity, prefabs) == null) continue;
            var road = EntityManager.GetComponentData<Attached>(entity).m_Parent;
            Sync(EntityManager, entity, road, false);
        }
    }

    // Saved objects keep the component set they had when placed. Fit the
    // kiosk lights in place so the original lane and occupants stay intact.
    internal static bool Connect(EntityManager em, Entity entity, Entity road)
    {
        bool addSwitch = !em.HasComponent<StreetLight>(entity);
        bool addEffects = !em.HasBuffer<Game.Effects.EnabledEffect>(entity);
        if (addSwitch) em.AddComponent<StreetLight>(entity);
        if (addEffects) em.AddBuffer<Game.Effects.EnabledEffect>(entity);
        Sync(em, entity, road, addSwitch || addEffects);
        return addSwitch || addEffects;
    }

    private static void Sync(EntityManager em, Entity entity, Entity road, bool initialize)
    {
        var light = em.GetComponentData<StreetLight>(entity);
        var old = light.m_State;
        if (em.HasComponent<Road>(road) && !em.HasComponent<Overridden>(entity))
            StreetLightSystem.UpdateStreetLightState(ref light, em.GetComponentData<Road>(road));
        else
            light.m_State |= StreetLightState.TurnedOff;
        if (!initialize && light.m_State == old) return;
        em.SetComponentData(entity, light);
        if (!em.HasComponent<EffectsUpdated>(entity)) em.AddComponent<EffectsUpdated>(entity);
    }
}
