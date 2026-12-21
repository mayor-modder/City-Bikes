using System;
using Game.Prefabs;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;
using Point = System.Numerics.Vector3;

namespace Bikeshareprototype;

public partial class CityBikesBrandingSystem
{
    // One shared print and one fitted mesh for the whole van fleet. The existing
    // branding root already follows the interpolated vehicle transform.
    private Mesh? _vanWrapMesh;
    private Material? _vanWrapMaterial;
    private Texture2D? _vanWrapTexture;
    private bool _vanWrapUnavailable;
    private string VanWrapStatus => !_control.vanWrap ? "disabled" : _vanWrapUnavailable ? "fallback" :
        _vanWrapMesh == null ? "pending" : _vanWrapMaterial!.shader.name;

    private void ClearVanWrap()
    {
        if (_vanWrapMesh != null) Object.Destroy(_vanWrapMesh);
        if (_vanWrapMaterial != null) Object.Destroy(_vanWrapMaterial);
        if (_vanWrapTexture != null) Object.Destroy(_vanWrapTexture);
        _vanWrapMesh = null;
        _vanWrapMaterial = null;
        _vanWrapTexture = null;
        if (_plainVanLetters != null) Object.Destroy(_plainVanLetters);
        _plainVanLetters = null;
        _vanLanguage = "";
        _vanWrapUnavailable = false;
    }

    private bool TryApplyVanWrap(GameObject root, Entity prefab)
    {
        if (!_control.vanWrap || _vanWrapUnavailable) return false;
        bool building = _vanWrapMesh == null;
        try
        {
            if (building)
            {
                if (World.GetExistingSystemManaged<VanProbePrefabSystem>()?.UsesNorthAmericanBody != true ||
                    _prefabs.GetPrefab<PrefabBase>(prefab) is not ObjectGeometryPrefab body ||
                    body.name != VanProbePrefabSystem.PrefabName)
                {
                    _vanWrapUnavailable = true;
                    return false;
                }
                BuildVanWrap(FitVanWrap(body));
            }

            AttachPrint(root, _vanWrapMesh!, _vanWrapMaterial!);
            return true;
        }
        catch (Exception error)
        {
            // An incompatible model or shader must not disable station signs,
            // truck branding or the existing three-logo fallback.
            if (building) ClearVanWrap();
            _vanWrapUnavailable = true;
            Mod.Log.Warn("City Bikes using the original van logos: " + error.Message);
            return false;
        }
    }

    private static void AttachPrint(GameObject root, Mesh mesh, Material material)
    {
        GameObject? panel = null;
        try
        {
            panel = new GameObject("CityBikes_Wrap") { hideFlags = HideFlags.HideAndDontSave };
            panel.SetActive(false);
            panel.transform.SetParent(root.transform, false);
            panel.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = panel.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            UseVehicleDecalLayer(renderer);
            panel.SetActive(true);
        }
        catch
        {
            if (panel != null) Object.Destroy(panel);
            throw;
        }
    }

    private VanWrapLayout FitVanWrap(ObjectGeometryPrefab body)
    {
        foreach (var entry in body.m_Meshes)
        {
            if (entry.m_Mesh is not RenderPrefab render) continue;
            var meshes = render.ObtainMeshes();
            if (meshes == null) continue;
            try
            {
                if (meshes.Length == 0 || meshes[0] == null || !meshes[0].isReadable) continue;
                var source = meshes[0];
                if (source.vertexCount > 65535) continue;
                var rotation = Q(entry.m_Rotation);
                var offset = V(entry.m_Position);
                var positions = Array.ConvertAll(source.vertices, v =>
                {
                    var p = rotation * v + offset;
                    return new Point(p.x, p.y, p.z);
                });
                var indices = source.triangles;
                var fit = new VanWrapLayout(_control.vanRoofLettering);
                for (int i = 0; i + 2 < indices.Length; i += 3)
                    fit.AddTriangle(positions[indices[i]], positions[indices[i + 1]], positions[indices[i + 2]]);
                if (fit.Complete) return fit;
            }
            finally { render.ReleaseMeshes(); }
        }
        throw new InvalidOperationException("No readable van body matched the five print areas.");
    }

    private static void UseVehicleDecalLayer(MeshRenderer renderer)
    {
        // This HDRP version stores decal layers in the second byte. Leave
        // lighting and the other renderer flags intact.
        const int shift = 8;
        renderer.renderingLayerMask = (renderer.renderingLayerMask & ~((uint)DecalLayerEnum.Everything << shift))
            | ((uint)Game.Rendering.DecalLayers.Vehicles << shift);
    }

    private static void ConfigureVanPrint(Material material)
    {
        // Moving opaque prints can still pick up pavement even with decals
        // disabled. Draw after the ground decals, with fully opaque artwork
        // and depth writes so the van still occludes what is behind it.
        if (material.HasProperty("_SupportDecals")) material.SetFloat("_SupportDecals", 0);
        if (material.HasProperty("_TransparentZWrite")) material.SetFloat("_TransparentZWrite", 1);
        HDMaterial.SetSurfaceType(material, true);
        HDMaterial.SetRenderingPass(material, HDMaterial.RenderingPass.Default);
    }

    private Material CreateVehiclePrint(string name)
    {
        // Prefer paint that responds to daylight and shadow. Some players have
        // only the HDRP unlit shader loaded, which also supports a colour map.
        var shader = Shader.Find("HDRP/Lit");
        if (shader == null || !shader.isSupported) shader = _logoMaterial!.shader;
        var material = new Material(shader) { name = name, hideFlags = HideFlags.HideAndDontSave };
        try
        {
            if (!material.HasProperty("_BaseColorMap") && !material.HasProperty("_UnlitColorMap"))
                throw new InvalidOperationException("The vehicle shader has no colour map.");
            foreach (var key in new[] { "_BaseColor", "_UnlitColor", "_Color" })
                if (material.HasProperty(key)) material.SetColor(key, Color.white);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.3f);
            ConfigureVanPrint(material);
            if (material.HasProperty("_UnlitColorMap")) material.EnableKeyword("_UNLIT_COLOR_MAP");
            return material;
        }
        catch { Object.Destroy(material); throw; }
    }

    private void BuildVanWrap(VanWrapLayout fit)
    {
        const string name = "CityBikesVanWrap";
        _vanWrapMaterial = CreateVehiclePrint(name);
        ApplyVanLettering();
        _vanWrapMesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        _vanWrapMesh.SetVertices(fit.Positions.ConvertAll(p => new Vector3(p.X, p.Y, p.Z)));
        _vanWrapMesh.SetUVs(0, fit.TexCoords.ConvertAll(p => new Vector2(p.X, p.Y)));
        _vanWrapMesh.SetTriangles(fit.Indices, 0);
        _vanWrapMesh.RecalculateNormals();
        _vanWrapMesh.RecalculateBounds();
        _vanWrapMesh.UploadMeshData(true);
        Mod.Log.Debug($"City Bikes van wrap fitted: {fit.Indices.Count / 3} triangles, {_vanWrapMaterial.shader.name}, roof lettering={_control.vanRoofLettering}.");
    }
}
