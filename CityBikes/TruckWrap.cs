using System;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;
using Point = System.Numerics.Vector3;

namespace Bikeshareprototype;

public partial class CityBikesBrandingSystem
{
    private Mesh? _truckMesh;
    private Material? _truckMaterial;
    private Texture2D? _truckTexture;
    private bool _truckUnavailable;
    private string _truckLanguage = "";
    private string TruckWrapStatus => _truckUnavailable ? "fallback" : _truckMesh == null ? "pending" : _truckLanguage;

    private void ClearTruckWrap()
    {
        if (_truckMesh != null) Object.Destroy(_truckMesh);
        if (_truckMaterial != null) Object.Destroy(_truckMaterial);
        if (_truckTexture != null) Object.Destroy(_truckTexture);
        _truckMesh = null;
        _truckMaterial = null;
        _truckTexture = null;
        _truckUnavailable = false;
        _truckLanguage = "";
    }

    private bool TryApplyTruckWrap(GameObject root, HeavyCollectorPrefabSystem native,
        Vector3 offset, Vector3 min, Vector3 max)
    {
        if (_truckUnavailable) return false;
        bool building = _truckMesh == null;
        try
        {
            if (building)
            {
                static Point Local(Vector3 v) => new(v.x, v.y, v.z);
                if (native.ContainerPrefab?.name != "TruckTrailer02_Container01" ||
                    !TruckWrapLayout.Fits(Local(min-offset), Local(max-offset)))
                    throw new InvalidOperationException("Unexpected container dimensions.");

                const string name = "CityBikesTruckWrap";
                _truckMaterial = CreateVehiclePrint(name);
                ApplyTruckLettering();
                var layout = new TruckWrapLayout();
                _truckMesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
                _truckMesh.SetVertices(layout.Positions.ConvertAll(p => new Vector3(p.X, p.Y, p.Z) + offset));
                _truckMesh.SetUVs(0, layout.TexCoords.ConvertAll(p => new Vector2(p.X, p.Y)));
                _truckMesh.SetTriangles(layout.Indices, 0);
                _truckMesh.RecalculateNormals();
                _truckMesh.RecalculateBounds();
                _truckMesh.UploadMeshData(true);
            }
            AttachPrint(root, _truckMesh!, _truckMaterial!);
            return true;
        }
        catch (Exception error)
        {
            if (building) ClearTruckWrap();
            _truckUnavailable = true;
            Mod.Log.Warn("City Bikes using the original truck logos: " + error.Message);
            return false;
        }
    }

    private void RefreshTruckLettering()
    {
        if (_truckMaterial == null || _truckLanguage == _stationLanguage) return;
        try { ApplyTruckLettering(); }
        catch (Exception error) { Mod.Log.Warn("City Bikes kept the previous truck artwork: " + error.Message); }
    }

    private void ApplyTruckLettering()
    {
        var language = _stationLanguage;
        Color32[] letters;
        try { letters = ReadVanType(language); }
        catch (Exception) when (language != StationSignLanguage.English)
        {
            language = StationSignLanguage.English;
            letters = ReadVanType(language);
        }
        var pixels = ReadBrandingPixels("Bikeshareprototype.TruckWrap.png", out int width, out int height);
        if (width != TruckWrapLayout.Size || height != TruckWrapLayout.Size)
            throw new InvalidDataException("Invalid truck print dimensions.");
        foreach (var (source, destination, count) in TruckWrapLayout.LetterRows())
            for (int i = 0; i < count; ++i)
                PrintLetter(ref pixels[destination + i], letters[source + i].a);

        var replacement = MakePrint("CityBikesTruckWrap", pixels, width, height, 4);
        try { SetTextureMaps(_truckMaterial!, replacement); }
        catch { Object.Destroy(replacement); throw; }
        var previous = _truckTexture;
        _truckTexture = replacement;
        _truckLanguage = language;
        if (previous != null) Object.Destroy(previous);
    }
}
