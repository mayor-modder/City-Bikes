using Game;
using Game.Common;
using Game.Effects;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using SubLane = Game.Net.SubLane;

namespace Bikeshareprototype;

// Align the lamps after native transforms. Hide displaced road lights for
// the duration of light culling only, without changing the saved street.
public sealed partial class SidewalkLightPositions : GameSystemBase
{
    private EntityQuery _owners;
    private EffectControlSystem _control=null!;
    private NativeList<DisplacedLight> _displaced;
    private JobHandle _lightJob;
    private bool _pending;
    private bool _reported;

    protected override void OnCreate()
    {
        base.OnCreate();
        _control=World.GetOrCreateSystemManaged<EffectControlSystem>();
        _displaced=new NativeList<DisplacedLight>(Allocator.Persistent);
        _owners=GetEntityQuery(ComponentType.ReadOnly<Game.Objects.NetObject>(),ComponentType.ReadOnly<StreetLight>(),
            ComponentType.ReadOnly<EnabledEffect>(),ComponentType.ReadOnly<SubLane>(),ComponentType.ReadOnly<PrefabRef>(),
            ComponentType.Exclude<Deleted>());
        RequireForUpdate(_owners);
    }

    protected override void OnDestroy()
    {
        _lightJob.Complete();
        if (_displaced.IsCreated) _displaced.Dispose();
        base.OnDestroy();
    }

    protected override void OnUpdate()
    {
        var catalog=World.GetExistingSystemManaged<BikeshareStationPrefabSystem>();
        if (catalog==null || catalog.DockLanePrefab==Entity.Null) return;
        var job=new AlignLamps {
            Owners=GetEntityTypeHandle(), Prefabs=GetComponentTypeHandle<PrefabRef>(true),
            Lanes=GetBufferTypeHandle<SubLane>(true), Enabled=GetBufferTypeHandle<EnabledEffect>(true),
            Curves=GetComponentLookup<Curve>(true), Sources=GetBufferLookup<Effect>(true),
            Stations=catalog.SidewalkPrefabs(),
            Attached=GetComponentLookup<Attached>(true), Temporary=GetComponentLookup<Game.Tools.Temp>(true),
            Lights=GetComponentLookup<StreetLight>(true), Overridden=GetComponentLookup<Overridden>(true),
            Transforms=GetComponentLookup<Transform>(true), Parts=GetBufferLookup<Game.Objects.SubObject>(true),
            RoadEffects=GetBufferLookup<EnabledEffect>(true), Displaced=_displaced,
            Effects=_control.GetEnabledData(false,out var writers)
        };
        foreach (var layout in SidewalkLayout.All)
        {
            job.Lengths.Add(layout.LaneLength);
            job.FirstPole.Add(job.Poles.Length);
            foreach (int after in layout.PolesAfter) job.Poles.Add(layout.Pole(after));
        }
        job.FirstPole.Add(job.Poles.Length);
        _lightJob=job.Schedule(_owners,JobHandle.CombineDependencies(Dependency,writers,_lightJob));
        Dependency=_lightJob;
        _control.AddEnabledDataWriter(_lightJob);
        _pending=true;
    }

    private struct DisplacedLight
    {
        public Entity Owner;
        public int Index, Effect;
        public float Intensity;
    }

    internal void Restore()
    {
        if (!_pending) return;
        _pending=false;
        if (!_reported && _lightJob.IsCompleted)
        {
            _lightJob.Complete();
            if (_displaced.Length!=0)
            {
                Mod.Log.Info($"Sidewalk stations replaced {_displaced.Length} active light effects on hidden road poles.");
                _reported=true;
            }
        }
        var job=new RestoreIntensity { Displaced=_displaced, Effects=_control.GetEnabledData(false,out var readers) };
        _lightJob=job.Schedule(JobHandle.CombineDependencies(_lightJob,readers));
        _control.AddEnabledDataWriter(_lightJob);
    }

    [BurstCompile]
    private struct RestoreIntensity : IJob
    {
        public NativeList<DisplacedLight> Displaced;
        public NativeList<EnabledEffectData> Effects;
        public void Execute()
        {
            foreach (var item in Displaced)
            {
                if ((uint)item.Index >= (uint)Effects.Length) continue;
                ref var effect=ref Effects.ElementAt(item.Index);
                if (effect.m_Owner==item.Owner && effect.m_EffectIndex==item.Effect && effect.m_Intensity==0f)
                    effect.m_Intensity=item.Intensity;
            }
            Displaced.Clear();
        }
    }

    [BurstCompile]
    private struct AlignLamps : IJobChunk
    {
        [ReadOnly] public EntityTypeHandle Owners;
        [ReadOnly] public ComponentTypeHandle<PrefabRef> Prefabs;
        [ReadOnly] public BufferTypeHandle<SubLane> Lanes;
        [ReadOnly] public BufferTypeHandle<EnabledEffect> Enabled;
        [ReadOnly] public ComponentLookup<Curve> Curves;
        [ReadOnly] public BufferLookup<Effect> Sources;
        [ReadOnly] public ComponentLookup<Attached> Attached;
        [ReadOnly] public ComponentLookup<Game.Tools.Temp> Temporary;
        [ReadOnly] public ComponentLookup<StreetLight> Lights;
        [ReadOnly] public ComponentLookup<Overridden> Overridden;
        [ReadOnly] public ComponentLookup<Transform> Transforms;
        [ReadOnly] public BufferLookup<Game.Objects.SubObject> Parts;
        [ReadOnly] public BufferLookup<EnabledEffect> RoadEffects;
        public NativeList<DisplacedLight> Displaced;
        public FixedList32Bytes<Entity> Stations;
        public FixedList32Bytes<float> Lengths;
        public FixedList32Bytes<int> FirstPole;
        public FixedList128Bytes<float3> Poles;
        public NativeList<EnabledEffectData> Effects;

        // The road power switch does not check Overridden. An invisible pole
        // can still contribute a light. Use the fitted clearance objects so
        // the check follows the curb and excludes lights on other levels.
        private void HideDisplaced(Entity station)
        {
            if (Temporary.HasComponent(station) || Overridden.HasComponent(station) ||
                !Attached.TryGetComponent(station,out var attachment) ||
                !Parts.TryGetBuffer(attachment.m_Parent,out var road) ||
                !Parts.TryGetBuffer(station,out var sections)) return;
            foreach (var part in road)
            {
                var pole=part.m_SubObject;
                if (!Overridden.HasComponent(pole) || !Lights.HasComponent(pole) ||
                    !RoadEffects.TryGetBuffer(pole,out var enabled) || enabled.Length==0 ||
                    !Transforms.TryGetComponent(pole,out var pose) || !WithinRow(sections,pose.m_Position)) continue;
                foreach (var entry in enabled)
                {
                    int index=entry.m_EnabledIndex;
                    if ((uint)index>=(uint)Effects.Length) continue;
                    ref var light=ref Effects.ElementAt(index);
                    const EnabledEffectFlags required=EnabledEffectFlags.IsEnabled | EnabledEffectFlags.IsLight;
                    if (light.m_Owner!=pole || light.m_EffectIndex!=entry.m_EffectIndex ||
                        (light.m_Flags & required)!=required || light.m_Intensity==0f) continue;
                    Displaced.Add(new DisplacedLight { Owner=pole, Index=index, Effect=entry.m_EffectIndex,
                        Intensity=light.m_Intensity });
                    light.m_Intensity=0f;
                }
            }
        }

        private bool WithinRow(DynamicBuffer<Game.Objects.SubObject> sections,float3 point)
        {
            // Each 1.28 m x 1.4 m clearance has a 0.95 m half diagonal.
            // Include 25 cm for the base of a pole touching the edge.
            foreach (var section in sections)
                if (Transforms.TryGetComponent(section.m_SubObject,out var pose) &&
                    math.distancesq(pose.m_Position,point) <= 1.2f*1.2f) return true;
            return false;
        }

        public void Execute(in ArchetypeChunk chunk,int unfilteredChunkIndex,bool useEnabledMask,in v128 chunkEnabledMask)
        {
            var entities=chunk.GetNativeArray(Owners);
            var prefabs=chunk.GetNativeArray(ref Prefabs);
            var lanes=chunk.GetBufferAccessor(ref Lanes);
            var lights=chunk.GetBufferAccessor(ref Enabled);
            for(int i=0;i<chunk.Count;i++)
            {
                var prefab=prefabs[i].m_Prefab;
                int layout=Stations.IndexOf(prefab);
                if (layout<0 || lights[i].Length==0 || lanes[i].Length!=1 ||
                    !Curves.TryGetComponent(lanes[i][0].m_SubLane,out var curve) ||
                    !Sources.TryGetBuffer(prefab,out var sources)) continue;
                HideDisplaced(entities[i]);
                var row=new SidewalkRow(curve.m_Bezier,Lengths[layout]);
                foreach(var entry in lights[i])
                {
                    int index=entry.m_EnabledIndex, n=entry.m_EffectIndex;
                    if ((uint)index>=(uint)Effects.Length || (uint)n>=(uint)sources.Length) continue;
                    ref var light=ref Effects.ElementAt(index);
                    if (light.m_Owner!=entities[i] || light.m_EffectIndex!=n ||
                        (light.m_Flags & EnabledEffectFlags.IsEnabled)==0) continue;
                    var source=sources[n];
                    // Both optics rotate about the same foot, including the sideways kiosk arm.
                    int mount=FirstPole[layout]+n/2;
                    if (mount>=FirstPole[layout+1]) continue;
                    var anchor=Poles[mount];
                    var pole=row.Pose(anchor);
                    light.m_Position=ObjectUtils.LocalToWorld(pole,source.m_Position-anchor);
                    light.m_Rotation=math.mul(pole.m_Rotation,source.m_Rotation);
                }
            }
        }
    }
}

public sealed partial class RestoreStreetLights : GameSystemBase
{
    protected override void OnUpdate() => World.GetExistingSystemManaged<SidewalkLightPositions>()?.Restore();
}
