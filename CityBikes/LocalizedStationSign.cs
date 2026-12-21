using System;
using System.IO;
using System.Reflection;
using Game.SceneFlow;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Bikeshareprototype;

public partial class CityBikesBrandingSystem
{
    private string _requestedLanguage = "";
    private string _stationLanguage = "";

    // Called on the existing branding scan, also while paused. Both sides of
    // every sign share this one material. A language change needs no new signs.
    private void RefreshStationSign()
    {
        string language = StationSignLanguage.Resolve(GameManager.instance.localizationManager?.activeLocaleId);
        if (_signArt != null && _requestedLanguage == language) return;
        _requestedLanguage = language;
        var previous = _signArt;
        Texture2D replacement;
        try
        {
            replacement = CreateStationSign(language);
        }
        catch (Exception error) when (language != StationSignLanguage.English)
        {
            Mod.Log.Warn($"City Bikes station sign unavailable for {language}. Using English. {error.Message}");
            language = StationSignLanguage.English;
            if (previous != null && _stationLanguage == language) return;
            replacement = CreateStationSign(language);
        }

        if (_signMaterial != null) SetTextureMaps(_signMaterial, replacement);
        _signArt = replacement;
        _stationLanguage = language;
        RefreshVanLettering();
        RefreshTruckLettering();
        if (previous != null) Object.Destroy(previous);
    }

    private static void SetTextureMaps(Material material, Texture texture)
    {
        foreach (var key in new[] { "_UnlitColorMap", "_BaseColorMap", "_MainTex" })
            if (material.HasProperty(key)) material.SetTexture(key, texture);
    }

    private static Color32[] ReadBrandingPixels(string resource, out int width, out int height)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"Missing branding asset {resource}.");
        using var reader = new BinaryReader(stream);
        var decoder = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
        try
        {
            if (!ImageConversion.LoadImage(decoder, reader.ReadBytes(checked((int)stream.Length)), false))
                throw new InvalidDataException($"Invalid branding asset {resource}.");
            width = decoder.width;
            height = decoder.height;
            return decoder.GetPixels32();
        }
        finally { Object.Destroy(decoder); }
    }

    private static void PrintLetter(ref Color32 pixel, byte alpha)
    {
        if (alpha == 0) return;
        pixel.r = StationSignLanguage.Letter(pixel.r, alpha);
        pixel.g = StationSignLanguage.Letter(pixel.g, alpha);
        pixel.b = StationSignLanguage.Letter(pixel.b, alpha);
    }

    private static Texture2D CreateStationSign(string language)
    {
        var letters = ReadBrandingPixels($"Bikeshareprototype.StationText.{language}.png", out var w, out var h);
        var poster = ReadBrandingPixels("Bikeshareprototype.CityBikesSign.png", out var width, out var height);
        if (width != w || h > height) throw new InvalidDataException("Sign lettering does not fit the artwork.");

        // Unity returns pixels bottom row first. The type starts at the top left.
        int start = poster.Length - letters.Length;
        for (int i = 0; i < letters.Length; ++i)
            PrintLetter(ref poster[start + i], letters[i].a);

        return MakePrint("CityBikesSign", poster, width, height, 8);
    }

    private static Texture2D MakePrint(string name, Color32[] pixels, int width, int height, int anisotropy)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true, false)
        {
            name = name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear, anisoLevel = anisotropy
        };
        try
        {
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }
        catch
        {
            Object.Destroy(texture);
            throw;
        }
    }
}
