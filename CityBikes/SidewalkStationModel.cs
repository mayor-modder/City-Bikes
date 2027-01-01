using System;
using System.Collections.Generic;
using System.Linq;
using Game.Common;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;
using Temp = Game.Tools.Temp;
using TempFlags = Game.Tools.TempFlags;
using Transform = Game.Objects.Transform;

namespace Bikeshareprototype;

public partial class CityBikesBrandingSystem
{
    private EntityQuery _sidewalkObjects;
    private sealed class DockVisual
    {
        internal readonly SidewalkLayout Layout;
        internal readonly UnityEngine.Transform Root;
        private readonly MeshRenderer[] _renderers;
        private readonly MeshFilter[] _filters;
        private readonly UnityEngine.Transform _sign;
        private Mesh[]? _fitted;
        private SidewalkRow _row;
        internal bool Lit;

        internal DockVisual(SidewalkLayout layout, GameObject root, MeshRenderer[] renderers,
            MeshFilter[] filters, GameObject sign)
        {
            Layout=layout; Root=root.transform; _renderers=renderers; _filters=filters; _sign=sign.transform;
        }

        internal void SetLighting(bool lit, Material paint)
        {
            foreach (var renderer in _renderers) renderer.sharedMaterial=paint;
            Lit=lit;
        }

        internal void Fit(SidewalkRow row, Mesh[] flat)
        {
            if (row.Near(_row)) return;
            var fitted=row.Near(default) ? null : BuildSidewalkLevels(Layout,row);
            var meshes=fitted ?? flat;
            for (int i=0;i<_filters.Length;i++) _filters[i].sharedMesh=meshes[i];
            ReleaseLevels(_fitted);
            _fitted=fitted;
            _row=row;
            var kiosk=row.Pose(Layout.Kiosk());
            _sign.localPosition=V(kiosk.m_Position);
            _sign.localRotation=Q(kiosk.m_Rotation);
        }

        internal void Clear()
        {
            ReleaseLevels(_fitted);
            Object.Destroy(Root.gameObject);
        }
    }

    private readonly Dictionary<Entity,DockVisual> _streetVisuals = new();
    private readonly HashSet<Entity> _streetSeen = new();
    private float _nextStreet;
    private DockPaint? _dockPaint, _litDockPaint;
    private readonly Dictionary<SidewalkLayout, Mesh[]> _hardware = new();
    private bool _streetFailure;

    private void ClearSidewalkVisuals()
    {
        foreach (var visual in _streetVisuals.Values) visual.Clear();
        _streetVisuals.Clear(); _streetSeen.Clear(); _nextStreet = 0; _streetFailure = false;
        _dockPaint?.Clear();
        _litDockPaint?.Clear();
        _dockPaint = _litDockPaint = null;
        foreach (var levels in _hardware.Values) ReleaseLevels(levels);
        _hardware.Clear();
    }

    private void UpdateSidewalkVisuals()
    {
        if (_streetFailure || UnityEngine.Time.unscaledTime < _nextStreet) return;
        _nextStreet = UnityEngine.Time.unscaledTime + .15f;
        try
        {
            var catalog = World.GetExistingSystemManaged<BikeshareStationPrefabSystem>();
            if (catalog == null) return;
            var prefabs = catalog.SidewalkPrefabs();
            _streetSeen.Clear();
            using var entities = _sidewalkObjects.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                var entity = entities[i];
                if (SidewalkStation.Layout(EntityManager, entity, prefabs) is not { } layout ||
                    EntityManager.HasComponent<Game.Tools.Hidden>(entity) ||
                    EntityManager.HasComponent<Overridden>(entity)) continue;
                // The default tool hides the original and draws a temporary
                // selection. Keep its fitted meshes, lights and motion history.
                // A moved preview must still follow its own lane.
                if (EntityManager.HasComponent<Temp>(entity))
                {
                    var temp = EntityManager.GetComponentData<Temp>(entity);
                    if (UseOriginalVisual(temp.m_Flags) &&
                        SidewalkStation.Layout(EntityManager,temp.m_Original,prefabs) == layout &&
                        EntityManager.HasComponent<Transform>(temp.m_Original) &&
                        !EntityManager.HasComponent<Deleted>(temp.m_Original))
                        entity = temp.m_Original;
                }
                if (_streetSeen.Contains(entity)) continue;
                if (!_streetVisuals.TryGetValue(entity, out var visual) || visual.Layout != layout)
                {
                    if (!PrepareMaterials()) continue;
                    visual?.Clear();
                    visual = CreateSidewalkVisual(layout);
                    _streetVisuals[entity] = visual;
                }
                _streetSeen.Add(entity);
                var transform = EntityManager.GetComponentData<Transform>(entity);
                var position=V(transform.m_Position);
                var rotation=Q(transform.m_Rotation);
                if (visual.Root.position!=position || visual.Root.rotation!=rotation)
                    visual.Root.SetPositionAndRotation(position,rotation);
                var lane=SidewalkRow.Lane(EntityManager,entity,catalog.DockLanePrefab);
                if (lane!=Entity.Null)
                {
                    var curve=EntityManager.GetComponentData<Game.Net.Curve>(lane);
                    var row=new SidewalkRow(curve.m_Bezier,layout.LaneLength).Local(transform);
                    visual.Fit(row.IsFlat ? default : row,_hardware[layout]);
                }
                bool lit = EntityManager.HasComponent<Game.Objects.StreetLight>(entity)
                    ? (EntityManager.GetComponentData<Game.Objects.StreetLight>(entity).m_State &
                       Game.Objects.StreetLightState.TurnedOff) == 0
                    : EntityManager.HasComponent<Game.Objects.Attached>(entity) &&
                      RoadLit(EntityManager.GetComponentData<Game.Objects.Attached>(entity).m_Parent);
                if (lit != visual.Lit)
                {
                    visual.SetLighting(lit, (lit ? _litDockPaint : _dockPaint)!.Material);
                }
            }
            if (_streetSeen.Count == _streetVisuals.Count) return;
            foreach (var entity in _streetVisuals.Keys.Where(e=>!_streetSeen.Contains(e)).ToArray())
            {
                _streetVisuals[entity].Clear();
                _streetVisuals.Remove(entity);
            }
        }
        catch (Exception e)
        {
            _streetFailure = true;
            Mod.Log.Warn("Could not draw sidewalk stations: " + e);
        }
    }

    internal static bool UseOriginalVisual(TempFlags flags) =>
        (flags & (TempFlags.Select | TempFlags.Delete | TempFlags.Duplicate)) != 0 &&
        (flags & (TempFlags.Dragging | TempFlags.Modify | TempFlags.Create | TempFlags.Upgrade)) == 0;

    private bool RoadLit(Entity road) => EntityManager.HasComponent<Game.Net.Road>(road) &&
        (EntityManager.GetComponentData<Game.Net.Road>(road).m_Flags & Game.Net.RoadFlags.LightsOff) == 0;

    // HDRP/Lit can sample road markings behind the mesh even with decals
    // disabled. Use an opaque unlit surface with shaded faces. Each paint
    // has a dark and light swatch, with a second row above the dock lights.
    private sealed class DockPaint
    {
        private const int Colors=8;
        internal readonly Material Material;
        private readonly Texture2D _palette;

        internal DockPaint(Shader shader, bool lit)
        {
            const HideFlags flags=HideFlags.HideAndDontSave;
            _palette=new Texture2D(2,Colors*2,TextureFormat.RGBA32,false,false)
            {
                name="City Bikes dock paint", hideFlags=flags,
                filterMode=FilterMode.Bilinear, wrapMode=TextureWrapMode.Clamp
            };
            try
            {
                var pixels=new Color32[Colors*4];
                Color32 Swatch(int rgb) => new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
                void Row(int index, int dark, int light, int upperDark, int upperLight)
                {
                    int i=index*4;
                    pixels[i]=Swatch(dark);
                    pixels[i+1]=Swatch(light);
                    pixels[i+2]=Swatch(lit ? upperDark : dark);
                    pixels[i+3]=Swatch(lit ? upperLight : light);
                }
                Row(0,0x03132e,0x385782,0x020923,0x0b2146); // navy
                Row(1,0x045a5c,0x16baac,0x033937,0x098988); // teal
                Row(2,0x866903,0xffdf18,0x584500,0xb69c09); // yellow
                Row(3,0x1c2833,0x637886,0x1c2833,0x637886);
                Row(4,0x51606c,0xbac9d0,0x51606c,0xbac9d0);
                Row(5,0x060c14,0x243243,0x060c14,0x243243);
                Row(6,lit ? 0xffce09 : 0x856807,0xffdf18,0xffce09,0xffdf18);
                Row(7,0x909aa1,0xd3d9d9,0xfff4d8,0xfff4d8);
                _palette.SetPixels32(pixels);
                _palette.Apply(false,true);
                Material=MakeMaterial(shader,Color.white,null);
                Material.name=lit ? "City Bikes docks (lit)" : "City Bikes docks";
                SetTextureMaps(Material,_palette);
                HDMaterial.SetSurfaceType(Material,false);
                HDMaterial.SetRenderingPass(Material,HDMaterial.RenderingPass.Default);
                if (Material.HasProperty("_UnlitColorMap")) Material.EnableKeyword("_UNLIT_COLOR_MAP");
                Material.enableInstancing=true;
            }
            catch
            {
                Clear();
                throw;
            }
        }

        internal void Clear()
        {
            if (Material!=null) Object.Destroy(Material);
            Object.Destroy(_palette);
        }

        // Sample between texel centres. Height is local to each fitting,
        // so ground elevation and road slope never change the paint.
        internal static Vector2 UV(int color, float shade, float height) =>
            new Vector2(.25f+.5f*shade, (2*color+.5f+Mathf.Clamp01(height-2f))/(2*Colors));
    }

    private DockVisual CreateSidewalkVisual(SidewalkLayout layout)
    {
        const HideFlags flags=HideFlags.HideAndDontSave;
        if (_dockPaint == null || _litDockPaint == null)
        {
            var shader=Shader.Find("HDRP/Unlit");
            if (shader==null || !shader.isSupported) shader=_blackMaterial!.shader;
            _dockPaint ??= new DockPaint(shader,false);
            _litDockPaint ??= new DockPaint(shader,true);
        }
        if (!_hardware.TryGetValue(layout, out var meshes))
            _hardware.Add(layout, meshes = BuildSidewalkLevels(layout,default));
        var root = new GameObject("City Bikes sidewalk station") { hideFlags=flags };
        try
        {
            var filters=new MeshFilter[meshes.Length];
            var renderers=new MeshRenderer[meshes.Length];
            for (int i=0;i<meshes.Length;i++)
            {
                var level=new GameObject(meshes[i].name) { hideFlags=flags };
                level.transform.SetParent(root.transform,false);
                filters[i]=level.AddComponent<MeshFilter>();
                filters[i].sharedMesh=meshes[i];
                renderers[i]=level.AddComponent<MeshRenderer>();
                renderers[i].sharedMaterial=_dockPaint.Material;
                renderers[i].motionVectorGenerationMode=MotionVectorGenerationMode.Camera;
                UseVehicleDecalLayer(renderers[i]);
            }
            var sign=new GameObject("Kiosk artwork") { hideFlags=flags };
            sign.transform.SetParent(root.transform,false);
            sign.transform.localPosition=V(layout.Kiosk());
            foreach (var dir in new[]{-1,1})
            {
                var panel=Panel(sign,"Station sign", new Vector3(0,1.218f,.155f*dir),
                    Quaternion.Euler(0,dir==1?180:0,0),.627f,true);
                var face=panel.GetComponent<MeshRenderer>();
                face.motionVectorGenerationMode=MotionVectorGenerationMode.Camera;
                UseVehicleDecalLayer(face);
            }
            // Use mast height so a 30-space row loses small trim at the same
            // distance as a five-space row. Keep the sign until it is tiny.
            var faces=sign.GetComponentsInChildren<MeshRenderer>();
            var group=root.AddComponent<LODGroup>();
            group.SetLODs(new[] {
                new LOD(.09f, new Renderer[] {renderers[0],faces[0],faces[1]}),
                new LOD(.026f, new Renderer[] {renderers[1],faces[0],faces[1]}),
                new LOD(.004f, new Renderer[] {renderers[2]})
            });
            group.localReferencePoint=new Vector3(0,2.65f,0);
            group.size=5.3f;
            return new DockVisual(layout,root,renderers,filters,sign);
        }
        catch { Object.Destroy(root); throw; }
    }

    private static void ReleaseLevels(Mesh[]? levels)
    {
        if (levels==null) return;
        foreach (var mesh in levels) if (mesh!=null) Object.Destroy(mesh);
    }

    // Flat rows share all levels. Curved rows use the same fitted lane at
    // every level and rebuild only if the lane changes.
    private static Mesh[] BuildSidewalkLevels(SidewalkLayout layout, SidewalkRow row)
    {
        var levels=new Mesh[3];
        try
        {
            for (int i=0;i<levels.Length;i++) levels[i]=BuildSidewalkMesh(layout,row,i);
            return levels;
        }
        catch { ReleaseLevels(levels); throw; }
    }

    private static Mesh BuildSidewalkMesh(SidewalkLayout layout, SidewalkRow row, int level)
    {
        var vertices=new List<Vector3>();
        var paint=new List<Vector2>();
        var indices=new List<int>();
        var kiosk=row.Pose(layout.Kiosk());
        var center=V(kiosk.m_Position);
        var rotation=Q(kiosk.m_Rotation);
        void Box(int color,float x,float y,float z,float width,float height,float depth,float radius=.005f)
        {
            // Share vertices within each flat face, keeping the normals sharp
            // between faces. Only the closest model needs bevels.
            int count=level==0 && width>=.06f && height>=.04f ? 12 : 4;
            radius=count==4 ? 0 : Math.Min(radius,Math.Min(width,depth)*.48f);
            int cap=vertices.Count;
            float bottom=y-height*.5f, top=y+height*.5f;
            for (int i=0;i<count;i++)
            {
                int corner=count==4 ? i : i/3;
                float dx=(corner==0||corner==3?1:-1)*(width*.5f-radius);
                float dz=(corner<=1?1:-1)*(depth*.5f-radius);
                if (count>4)
                {
                    float angle=(corner*2+i%3)*Mathf.PI*.25f;
                    dx+=Mathf.Cos(angle)*radius;
                    dz+=Mathf.Sin(angle)*radius;
                }
                vertices.Add(center+rotation*new Vector3(x+dx,bottom,z+dz));
                vertices.Add(center+rotation*new Vector3(x+dx,top,z+dz));
                paint.Add(DockPaint.UV(color,.04f,bottom));
                paint.Add(DockPaint.UV(color,1f,top));
            }
            void Tri(int a,int b,int c)
            {
                indices.Add(a); indices.Add(b); indices.Add(c);
            }
            for (int i=0;i<count;i++)
            {
                int a=cap+i*2, b=cap+((i+1)%count)*2;
                int wall=vertices.Count;
                vertices.Add(vertices[a]); vertices.Add(vertices[a+1]);
                vertices.Add(vertices[b+1]); vertices.Add(vertices[b]);
                // Give the bevels distinct faces and darken the foot of each panel.
                var edge=(vertices[b]-vertices[a]).normalized;
                float shade=.43f+.24f*edge.z-.14f*edge.x;
                var low=DockPaint.UV(color,shade-.13f,bottom);
                var high=DockPaint.UV(color,shade+.13f,top);
                paint.Add(low); paint.Add(high); paint.Add(high); paint.Add(low);
                Tri(wall,wall+1,wall+2); Tri(wall,wall+2,wall+3);
                if (i>0 && i<count-1)
                {
                    Tri(cap,a,b);
                    Tri(cap+1,b+1,a+1);
                }
            }
        }
        if (level==2)
        {
            Box(0,0,1.01f,0,.734f,2.02f,.272f);
            Box(1,0,1.84f,0,.74f,.10f,.28f);
        }
        else
        {
            Box(3,0,.029f,0,.774f,.058f,.376f,.025f);
            Box(5,0,.13f,0,.64f,.18f,.212f,.018f);
            Box(0,0,1.057f,0,.734f,1.922f,.272f,.045f);
            Box(2,0,1.96f,0,.741f,.044f,.278f,.045f);
            foreach (var dir in new[]{-1,1})
            {
                Box(5,0,1.22f,.137f*dir,.668f,1.062f,.028f);
                Box(1,0,1.842f,.137f*dir,.606f,.046f,.01f);
                if (level!=0) continue;
                Box(5,-.17f*dir,.522f,.138f*dir,.243f,.158f,.032f);
                Box(6,-.17f*dir,.54f,.156f*dir,.161f,.019f,.005f);
                Box(4,-.17f*dir,.498f,.156f*dir,.12f,.008f,.005f);
                Box(5,.171f*dir,.533f,.14f*dir,.154f,.129f,.025f);
                for(int i=0;i<4;i++) Box(4,(.138f+i*.023f)*dir,.533f,.155f*dir,.009f,.055f-i*.008f,.005f);
                Box(4,0,.215f,.141f*dir,.645f,.048f,.011f);
            }
        }
        var facing=Q(SidewalkStation.Facing);
        for (int i=0;i<layout.Count;i++)
        {
            // The dock is at the front wheel, about 67 cm uphill/downhill
            // from the centre of an angled bike. Ground it at its own foot.
            var dock=row.Pose(layout.Section(i+1)+SidewalkStation.DockOffset);
            rotation=Q(dock.m_Rotation)*facing;
            center=V(dock.m_Position)-rotation*new Vector3(0,0,.82f);
            if (level==2)
            {
                Box(0,0,.335f,.852f,.18f,.67f,.25f);
                Box(1,0,.515f,.852f,.185f,.115f,.26f);
                continue;
            }
            Box(3,0,.018f,.776f,.19f,.036f,.402f,.014f);
            foreach (var dir in new[]{-1,1})
            {
                Box(0,dir*.065f,.244f,.832f,.049f,.465f,.236f,.019f);
                Box(1,dir*.066f,.516f,.829f,.052f,.107f,.242f,.014f);
                Box(4,dir*.065f,.294f,.714f,.038f,.16f,.054f);
                if (level!=0) continue;
                Box(5,dir*.066f,.587f,.836f,.057f,.039f,.207f);
                Box(6,dir*.065f,.61f,.836f,.043f,.012f,.123f);
                Box(4,dir*.052f,.043f,.698f,.022f,.042f,.245f);
            }
            Box(0,0,.346f,.963f,.165f,.647f,.042f,.013f);
            Box(6,0,.677f,.954f,.166f,.036f,.068f);
        }
        foreach (var after in layout.PolesAfter)
        {
            var pose=row.Pose(layout.Pole(after));
            center=V(pose.m_Position);
            bool onKiosk = after == SidewalkLayout.KioskMount;
            rotation=Q(pose.m_Rotation);
            if (level==2)
            {
                Box(0,0,2.63f,0,.108f,5.26f,.155f);
            }
            else if (onKiosk)
            {
                // Seat the mast in a stepped collar on the kiosk roof, clear of both signs.
                Box(0,0,2.04f,0,.30f,.078f,.225f,.018f);
                Box(0,0,2.099f,0,.177f,.085f,.177f,.012f);
                Box(0,0,3.635f,0,.122f,3.25f,.155f,.014f);
            }
            else
            {
                // The narrow face sits between the two front wheels.
                rotation*=facing;
                Box(0,0,2.63f,0,.058f,5.26f,.155f,.011f);
                Box(3,0,.10f,0,.096f,.20f,.178f,.014f);
            }
            if (level<2)
            {
                Box(1,0,3.035f,0,onKiosk ? .13f : .067f,.085f,.162f,.01f);
                Box(2,0,5.075f,0,onKiosk ? .13f : .068f,.13f,.162f,.008f);
            }
            rotation=Q(pose.m_Rotation);
            Head(V(SidewalkLighting.StreetHead), .38f, .91f);
            if (onKiosk) rotation*=Q(SidewalkLighting.KioskArm);
            Head(V(SidewalkLighting.DockHead), .30f, .68f);
        }

        void Head(Vector3 head, float width, float depth)
        {
            var reach = head.z - Mathf.Sign(head.z) * depth * .28f;
            Box(0,0,head.y,reach*.5f,.096f,.105f,Mathf.Abs(reach)+.06f,.025f);
            Box(0,0,head.y+.024f,head.z,width,.147f,depth,.058f);
            if (level<2) Box(1,0,head.y-.022f,head.z,width+.003f,.025f,depth+.005f,.01f);
            Box(7,0,head.y-.061f,head.z,width*.8f,.028f,depth*.84f,.012f);
        }

        var mesh=new Mesh { name=$"City Bikes dock hardware {layout.Count} LOD{level}", hideFlags=HideFlags.HideAndDontSave };
        if (vertices.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetUVs(0,paint);
        mesh.SetTriangles(indices,0);
        mesh.RecalculateNormals();mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }
}
