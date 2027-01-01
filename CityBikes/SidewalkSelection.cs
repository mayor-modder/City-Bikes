using System;
using Colossal.AssetPipeline;
using Colossal.IO.AssetDatabase;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Model = Colossal.AssetPipeline.Importers.ModelImporter.Model;

namespace Bikeshareprototype;

public partial class BikeshareStationPrefabSystem
{
    // Native picking and the blue outline both use the triangles of the
    // RenderPrefab, not the visible Unity mesh or the pedestrian clearance.
    // The two small boxes are shared by all stations in this game session.
    private ILocalAssetDatabase? _selectionAssets;
    private RenderPrefab? _dockShape, _kioskShape;

    private bool PrepareSelection()
    {
        if (_dockShape != null && _kioskShape != null) return true;
        if (!_prefabs.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab),"Bollard01",default),out var prefab) ||
            prefab is not StaticObjectPrefab source || !source.isBuiltin ||
            source.m_Meshes == null || source.m_Meshes.Length == 0 ||
            source.m_Meshes[0].m_Mesh is not RenderPrefab template || template.materialCount == 0)
            return false;

        // The game's mesh cache may unload and reload these assets on zoom.
        // Use its disposable storage, never the player's local asset library.
        var surface=template.GetSurfaceAsset(0);
        if (surface==null) return false;
        if (_selectionAssets==null)
        {
            _selectionAssets=AssetDatabase.GetTransient();
            _selectionAssets.MarkForDeletion();
            AssetDatabase.global.RegisterDatabase(_selectionAssets).GetAwaiter().GetResult();
        }
        _dockShape ??= SelectionBox("CityBikes_DockOutline",SidewalkStation.DockSize,surface);
        _kioskShape ??= SelectionBox("CityBikes_KioskOutline",SidewalkStation.KioskSize,surface);
        return true;
    }

    private RenderPrefab SelectionBox(string name, float3 size, SurfaceAsset surface)
    {
        // Eight corners, twelve outward-facing triangles. The origin is
        // the foot of the object, in the same coordinates as the artwork.
        var positions=new NativeArray<float3>(8,Allocator.Temp);
        var normals=new NativeArray<float3>(8,Allocator.Temp);
        for (int i=0;i<8;i++)
        {
            var corner=new float3(i&1,(i>>1)&1,(i>>2)&1);
            positions[i]=(corner-new float3(.5f,0,.5f))*size;
            normals[i]=math.normalize(corner-.5f);
        }
        var indices=new NativeArray<int>(new[] {
            0,2,1, 1,2,3,   4,5,6, 5,7,6,
            0,4,2, 2,4,6,   1,3,5, 3,7,5,
            0,1,4, 1,5,4,   2,6,3, 3,6,7
        },Allocator.Temp);
        var attributes=new[] {
            new Model.VertexData(VertexAttribute.Position,VertexAttributeFormat.Float32,3,positions.Reinterpret<byte>(12)),
            new Model.VertexData(VertexAttribute.Normal,VertexAttributeFormat.Float32,3,normals.Reinterpret<byte>(12))
        };
        var part=new SubMeshDescriptor(0,indices.Length) {
            vertexCount=positions.Length, bounds=new Bounds(new Vector3(0,size.y*.5f,0),size)
        };
        using var geometry=new Geometry(new[] { new Model(name,Matrix4x4.identity,positions.Length,
            indices,attributes,new[] {part},-1,null) });
        var asset=_selectionAssets!.AddAsset<GeometryAsset,Geometry>(name,geometry);
        asset.Save();
        asset.UnloadPartial(force:true);
        var shape=ScriptableObject.CreateInstance<RenderPrefab>();
        shape.name=name;
        shape.geometryAsset=asset;
        shape.surfaceAssets=new[] {surface};
        shape.bounds=geometry.CalcBounds();
        shape.surfaceArea=geometry.CalcSurfaceArea();
        shape.meshCount=1;
        shape.indexCount=indices.Length;
        shape.vertexCount=positions.Length;
        if (!_prefabs.AddPrefab(shape) || !_prefabs.TryGetEntity(shape,out var entity))
            throw new InvalidOperationException("Could not register " + name);
        // Outline-only meshes first become visible on hover. Cache these
        // two tiny shapes now so the first ray also hits their triangles.
        shape.ObtainMeshes();
        try
        {
            using var commands=new EntityCommandBuffer(Allocator.TempJob);
            Game.Rendering.ObjectMeshHelpers.CacheMeshData(shape,asset,entity,0,false,commands).Complete();
            commands.Playback(EntityManager);
        }
        catch (Exception ex)
        {
            Mod.Log.Warn("Loading " + name + " on demand: " + ex);
        }
        return shape;
    }

    protected override void OnDestroy()
    {
        if (_selectionAssets!=null && AssetDatabase.exists)
        {
            if (_dockShape!=null) _dockShape.ReleaseMeshes();
            if (_kioskShape!=null) _kioskShape.ReleaseMeshes();
            if (AssetDatabase.global.UnregisterDatabase(_selectionAssets).GetAwaiter().GetResult())
                _selectionAssets.Dispose();
        }
        base.OnDestroy();
    }
}
