using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Point = System.Numerics.Vector3;
using NetObject = Game.Objects.NetObject;
using ParkingLane = Game.Net.ParkingLane;
using SubLane = Game.Net.SubLane;
using Transform = Game.Objects.Transform;
using Temp = Game.Tools.Temp;
using TempFlags = Game.Tools.TempFlags;

namespace Bikeshareprototype;

// One native parking lane remains the source of placement for returning
// vehicles, station stock, the model, pedestrian obstacles and lights.
internal readonly struct SidewalkRow
{
    internal readonly Bezier4x3 Curve;
    private readonly float _length;

    internal SidewalkRow(Bezier4x3 curve, float length)
    {
        Curve=curve;
        _length=length;
    }

    internal static Entity Lane(EntityManager em, Entity station, Entity prefab)
    {
        if (!em.HasBuffer<SubLane>(station)) return Entity.Null;
        foreach (var item in em.GetBuffer<SubLane>(station,true))
        {
            var lane=item.m_SubLane;
            if (SidewalkStation.Matches(em,lane,prefab) && em.HasComponent<Curve>(lane) &&
                em.HasComponent<ParkingLane>(lane) && !em.HasComponent<Deleted>(lane)) return lane;
        }
        return Entity.Null;
    }

    internal SidewalkRow Local(Transform root)
    {
        var inv=ObjectUtils.InverseTransform(root);
        return new SidewalkRow(new Bezier4x3(ObjectUtils.WorldToLocal(inv,Curve.a),
            ObjectUtils.WorldToLocal(inv,Curve.b),ObjectUtils.WorldToLocal(inv,Curve.c),
            ObjectUtils.WorldToLocal(inv,Curve.d)),_length);
    }

    internal bool IsFlat
    {
        get
        {
            var mid=new float3(SidewalkLayout.CenterX,0,SidewalkLayout.LaneZ);
            var half=new float3(_length*.5f,0,0);
            return Near(new SidewalkRow(new Bezier4x3(mid+half,mid+half/3,mid-half/3,mid-half),_length));
        }
    }

    internal bool Near(SidewalkRow other)
    {
        if (_length==0 || other._length==0) return _length==other._length;
        const float tolerance=.002f*.002f;
        return math.distancesq(Curve.a,other.Curve.a)<tolerance && math.distancesq(Curve.b,other.Curve.b)<tolerance &&
            math.distancesq(Curve.c,other.Curve.c)<tolerance && math.distancesq(Curve.d,other.Curve.d)<tolerance;
    }

    // The kiosk extends just beyond the last parking space. Continue the
    // tangent there. Only yaw rotates the posts, even on a steep road.
    internal Transform Pose(float3 local)
    {
        if (_length==0) return new Transform(local,quaternion.identity);
        float t=.5f+(SidewalkLayout.CenterX-local.x)/_length;
        float u=math.saturate(t);
        var along=math.normalizesafe(-MathUtils.Tangent(Curve,u),new float3(1,0,0));
        var front=math.normalizesafe(new float3(-along.z,0,along.x),new float3(0,0,1));
        var p=MathUtils.Position(Curve,u)+along*((u-t)*_length)+front*(local.z-SidewalkLayout.LaneZ);
        return new Transform(p+new float3(0,local.y,0),quaternion.LookRotationSafe(front,math.up()));
    }
}

// Native object lanes start out straight. Shape only our dedicated lanes,
// after attachment and lane generation but before parking repair and routing.
public sealed partial class SidewalkLaneSystem : GameSystemBase
{
    private EntityQuery _all, _changes;
    private bool _loaded;
    private int _reported;
    private readonly List<Entity> _blocked = new();

    protected override void OnCreate()
    {
        base.OnCreate();
        _all=GetEntityQuery(ComponentType.ReadOnly<NetObject>(),ComponentType.ReadOnly<SubLane>(),
            ComponentType.ReadOnly<Attached>(),ComponentType.ReadOnly<Transform>(),ComponentType.ReadOnly<PrefabRef>(),
            ComponentType.Exclude<Deleted>());
        _changes=GetEntityQuery(ComponentType.ReadOnly<NetObject>(),ComponentType.ReadOnly<SubLane>(),
            ComponentType.ReadOnly<Attached>(),ComponentType.ReadOnly<Transform>(),ComponentType.ReadOnly<PrefabRef>(),
            ComponentType.ReadOnly<Updated>(),ComponentType.Exclude<Deleted>());
        RequireForUpdate(_all);
    }

    protected override void OnGameLoaded(Colossal.Serialization.Entities.Context context)
    {
        base.OnGameLoaded(context);
        _loaded=true;
    }

    protected override void OnUpdate()
    {
        _blocked.Clear();
        var query=_loaded ? _all : _changes;
        if (query.IsEmptyIgnoreFilter) return;
        var catalog=World.GetExistingSystemManaged<BikeshareStationPrefabSystem>();
        if (catalog==null || catalog.DockLanePrefab==Entity.Null) return;
        var prefabs=catalog.SidewalkPrefabs();
        var parkingPrefab=catalog.DockLanePrefab;
        if (!EntityManager.HasComponent<ParkingLaneData>(parkingPrefab)) return;
        var parkingData=EntityManager.GetComponentData<ParkingLaneData>(parkingPrefab);
        if (!(parkingData.m_SlotInterval>0)) return;
        bool diagnostics=CityBikesDiagnostics.Enabled;
        int relit=0;
        _loaded=false;
        using var entities=query.ToEntityArray(Allocator.Temp);
        foreach (var entity in entities)
        {
            var current=SidewalkStation.Layout(EntityManager,entity,prefabs);
            bool preview=false;
            if (EntityManager.HasComponent<Temp>(entity))
            {
                var temp=EntityManager.GetComponentData<Temp>(entity);
                if ((temp.m_Flags & (TempFlags.Delete | TempFlags.Select | TempFlags.Duplicate))!=0) continue;
                // A different rack needs its own station and fleet, even if
                // the placement tool tries to replace the original object.
                var previous=SidewalkStation.Layout(EntityManager,temp.m_Original,prefabs);
                if (previous!=current && EntityManager.HasComponent<NetObject>(temp.m_Original))
                    _blocked.Add(entity);
                else
                    preview=RequiresPlacementCheck(temp);
            }
            if (current is not { } layout) continue;
            var road=EntityManager.GetComponentData<Attached>(entity).m_Parent;
            if (!EntityManager.HasComponent<EdgeGeometry>(road) || EntityManager.HasComponent<Deleted>(road))
            {
                if (preview) _blocked.Add(entity);
                continue;
            }
            var root=EntityManager.GetComponentData<Transform>(entity);
            var edge=EntityManager.GetComponentData<EdgeGeometry>(road);
            var anchor=SurfaceAnchor(root,road,edge);
            var lane=SidewalkRow.Lane(EntityManager,entity,parkingPrefab);
            if (lane==Entity.Null || !EntityManager.HasComponent<Owner>(lane) ||
                EntityManager.GetComponentData<Owner>(lane).m_Owner!=entity ||
                !TryLane(anchor,edge,layout,out var curve,out bool contained) ||
                NetUtils.GetParkingSlotCount(curve,EntityManager.GetComponentData<ParkingLane>(lane),parkingData)!=layout.Count)
            {
                if (preview) _blocked.Add(entity);
                continue;
            }
            if (preview && !contained) _blocked.Add(entity);
            if (layout.PolesAfter.Length>0 && !EntityManager.HasComponent<Temp>(entity) &&
                SidewalkLightingSystem.Connect(EntityManager,entity,road)) relit++;
            // Older rows may still have free endpoints. GroundHeightSystem
            // can adjust a lane after a nearby edit without updating its
            // station. Match the two anchored ends created by LaneSystem.
            if (!EntityManager.HasComponent<Game.Net.Elevation>(lane))
                EntityManager.AddComponentData(lane,new Game.Net.Elevation(new float2(0)));
            var row=new SidewalkRow(curve.m_Bezier,layout.LaneLength);
            var original=EntityManager.GetComponentData<Curve>(lane);
            if (diagnostics && !EntityManager.HasComponent<Temp>(entity))
            {
                float t=.5f+SidewalkLayout.CenterX/layout.LaneLength;
                float before=MathUtils.Position(original.m_Bezier,t).y;
                float after=MathUtils.Position(curve.m_Bezier,t).y;
                if (math.abs(before-after)>.02f || math.abs(root.m_Position.y-after)>.02f)
                    Mod.Log.Info($"Sidewalk {layout.Count} at {root.m_Position.x:F1}: root {root.m_Position.y:F3}, area {anchor.m_Position.y:F3}, lane {before:F3} to {after:F3}, fits {contained}.");
            }
            if (!row.Near(new SidewalkRow(original.m_Bezier,layout.LaneLength)))
            {
                EntityManager.SetComponentData(lane,curve);
                // Reloaded lanes can predate the fitted curve. Let the game's
                // normal parking pass relocate occupants in their existing slots.
                if (!EntityManager.HasComponent<Updated>(lane)) EntityManager.AddComponent<Updated>(lane);
            }
            AlignObstacles(entity,catalog.ObstaclePrefab,catalog.KioskPrefab,layout,root,row);
        }
        if (relit!=0) Mod.Log.Info($"Connected lighting on {relit} existing sidewalk stations.");
    }


    // The game marks unchanged copies on neighbouring roads Essential too.
    // Still fit those rows, but only veto a new, relocated or upgraded station.
    internal static bool RequiresPlacementCheck(Temp temp) =>
        temp.m_Original==Entity.Null ||
        (temp.m_Flags & (TempFlags.Create | TempFlags.Modify | TempFlags.Upgrade))!=0;

    internal void ValidatePreviews()
    {
        foreach (var entity in _blocked)
        {
            if (!EntityManager.HasComponent<Temp>(entity) || !EntityManager.HasComponent<NetObject>(entity) ||
                EntityManager.HasComponent<Deleted>(entity)) continue;
            var data=EntityManager.GetComponentData<NetObject>(entity);
            data.m_Flags &= ~NetObjectFlags.IsClear;
            EntityManager.SetComponentData(entity,data);
        }
        _blocked.Clear();
    }

    // Use the same raised, buildable area as the game's road attachments.
    // A road surface mesh can sit below this level. Sampling the sidewalk
    // also works while the placement tool is still updating the parent.
    private Transform SurfaceAnchor(Transform root, Entity road, EdgeGeometry edge)
    {
        if (!EntityManager.HasComponent<Game.Net.Composition>(road)) return root;
        var prefab=EntityManager.GetComponentData<Game.Net.Composition>(road).m_Edge;
        if (!EntityManager.HasComponent<NetCompositionData>(prefab) ||
            !EntityManager.HasBuffer<NetCompositionArea>(prefab)) return root;
        float width=EntityManager.GetComponentData<NetCompositionData>(prefab).m_Width;
        if (!(width>0)) return root;
        var position=root.m_Position;
        var best=float.MaxValue;
        foreach (var area in EntityManager.GetBuffer<NetCompositionArea>(prefab,true))
        {
            if ((area.m_Flags & NetAreaFlags.Buildable)==0 || !(area.m_Width>0)) continue;
            float fraction=area.m_Position.x/width+.5f;
            Sample(MathUtils.Lerp(edge.m_Start.m_Left,edge.m_Start.m_Right,fraction),area);
            Sample(MathUtils.Lerp(edge.m_End.m_Left,edge.m_End.m_Right,fraction),area);
        }
        return root;

        void Sample(Bezier4x3 curve, NetCompositionArea area)
        {
            float distance=MathUtils.Distance(curve.xz,position.xz,out float t);
            if (!(distance<best && distance<=area.m_Width*.51f)) return;
            float y=MathUtils.Position(curve,t).y+area.m_Position.y;
            if (!(math.abs(y-position.y)<.5f)) return;
            best=distance;
            root.m_Position.y=y;
        }
    }

    private static bool TryLane(Transform root, EdgeGeometry edge, SidewalkLayout layout, out Curve lane, out bool contained)
    {
        lane=default;
        var inv=ObjectUtils.InverseTransform(root);
        Point Local(float3 v)
        {
            var p=ObjectUtils.WorldToLocal(inv,v);
            return new Point(p.x,p.y,p.z);
        }
        SidewalkProfile Profile(Bezier4x3 b) => new(Local(b.a),Local(b.b),Local(b.c),Local(b.d));
        float3 WorldPoint(Point p) => ObjectUtils.LocalToWorld(root,new float3(p.X,p.Y,p.Z));
        if (!SidewalkProfile.TryFit(layout,Profile(edge.m_Start.m_Left),Profile(edge.m_Start.m_Right),
            Profile(edge.m_End.m_Left),Profile(edge.m_End.m_Right),out var path,out contained)) return false;
        lane.m_Bezier=new Bezier4x3(WorldPoint(path.A),WorldPoint(path.B),WorldPoint(path.C),WorldPoint(path.D));
        lane.m_Length=MathUtils.Length(lane.m_Bezier);
        return math.isfinite(lane.m_Length);
    }

    private void AlignObstacles(Entity station, Entity dock, Entity kiosk, SidewalkLayout layout, Transform root, SidewalkRow row)
    {
        if (dock==Entity.Null || kiosk==Entity.Null || !EntityManager.HasBuffer<Game.Objects.SubObject>(station)) return;
        var inv=ObjectUtils.InverseTransform(root);
        // The buffer can be reordered on load. Match only owned clearances,
        // sorted from the kiosk end, independent of their previous heights.
        var order=new FixedList512Bytes<Entity>();
        var keys=new FixedList512Bytes<float>();
        foreach (var part in EntityManager.GetBuffer<Game.Objects.SubObject>(station,true))
        {
            var child=part.m_SubObject;
            if ((!SidewalkStation.Matches(EntityManager,child,dock) && !SidewalkStation.Matches(EntityManager,child,kiosk)) ||
                EntityManager.HasComponent<Deleted>(child) ||
                !EntityManager.HasComponent<Transform>(child) || !EntityManager.HasComponent<Owner>(child) ||
                EntityManager.GetComponentData<Owner>(child).m_Owner!=station) continue;
            if (order.Length>layout.Count) return;
            var local=ObjectUtils.WorldToLocal(inv,EntityManager.GetComponentData<Transform>(child).m_Position);
            int i=order.Length;
            order.Add(child);
            keys.Add(local.x);
            while(i>0 && keys[i-1]>local.x)
            {
                keys[i]=keys[i-1]; order[i]=order[i-1]; i--;
            }
            keys[i]=local.x; order[i]=child;
        }
        if (CityBikesDiagnostics.Enabled && (_reported & (1 << layout.Count)) == 0 &&
            !EntityManager.HasComponent<Game.Tools.Temp>(station))
        {
            _reported |= 1 << layout.Count;
            Mod.Log.Info($"Sidewalk {layout.Count}: {order.Length} of {layout.Count+1} fitted clearance objects.");
        }
        if (order.Length!=layout.Count+1) return;
        for(int i=0;i<order.Length;i++)
        {
            // The visible post follows the curve at the front wheel, not
            // the slot centre. Undo the local mesh offset after fitting it.
            var offset=i==0 ? SidewalkStation.KioskOffset : SidewalkStation.DockOffset;
            var pose=row.Pose(layout.Section(i)+offset);
            pose.m_Position-=math.mul(pose.m_Rotation,offset);
            var child=order[i];
            // Early prototype saves used a dock clearance for the kiosk.
            // Keep the entity, its owner and the station's parking lane.
            var target=i==0 ? kiosk : dock;
            bool changed=!SidewalkStation.Matches(EntityManager,child,target);
            if (changed)
            {
                EntityManager.SetComponentData(child,new PrefabRef { m_Prefab=target });
                if (!EntityManager.HasComponent<BatchesUpdated>(child)) EntityManager.AddComponent<BatchesUpdated>(child);
            }
            var previous=EntityManager.GetComponentData<Transform>(child);
            if (!changed && math.distancesq(previous.m_Position,pose.m_Position)<.000004f &&
                math.abs(math.dot(previous.m_Rotation.value,pose.m_Rotation.value))>.999999f) continue;
            EntityManager.SetComponentData(child,pose);
            if (!EntityManager.HasComponent<Updated>(child)) EntityManager.AddComponent<Updated>(child);
        }
    }
}

// The native initializer resets IsClear on every tool movement. Mark only
// the rejected preview afterwards so normal placement errors and undo apply.
public sealed partial class SidewalkPlacementSystem : GameSystemBase
{
    protected override void OnUpdate() =>
        World.GetExistingSystemManaged<SidewalkLaneSystem>()?.ValidatePreviews();
}
