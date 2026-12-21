using System;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Bikeshareprototype;

public partial class CityBikesBrandingSystem
{
    private string _vanLanguage = "";
    private Mesh? _plainVanLetters;

    // Existing vans keep their renderers and fitted mesh when the game language
    // changes. No van texture is allocated until a wrapped van actually exists.
    private void RefreshVanLettering()
    {
        if (_vanWrapMaterial == null && _plainVanLetters == null) return;
        try { ApplyVanLettering(); }
        catch (Exception error)
        {
            Mod.Log.Warn($"City Bikes kept the previous van artwork. {error.Message}");
        }
    }

    private static Color32[] ReadVanType(string language)
    {
        var letters = ReadBrandingPixels($"Bikeshareprototype.VanText.{language}.png", out int width, out int height);
        if (width != VanWrapLayout.TypeWidth || height != VanWrapLayout.TypeHeight)
            throw new InvalidDataException("Invalid van lettering dimensions.");
        return letters;
    }

    private void ApplyVanLettering()
    {
        var language = _stationLanguage;
        Color32[] letters;
        try { letters = ReadVanType(language); }
        catch (Exception error) when (language != StationSignLanguage.English)
        {
            Mod.Log.Warn($"City Bikes van lettering unavailable for {language}. Using English. {error.Message}");
            language = StationSignLanguage.English;
            letters = ReadVanType(language);
        }

        if (_vanWrapMaterial != null)
        {
            var print = ReadBrandingPixels("Bikeshareprototype.VanWrap.png", out int width, out int height);
            if (width != VanWrapLayout.AtlasSize || height != VanWrapLayout.AtlasSize)
                throw new InvalidDataException("Invalid van print atlas.");
            foreach (var (source, destination, count) in VanWrapLayout.LetterRows())
                for (int i = 0; i < count; ++i)
                    PrintLetter(ref print[destination + i], letters[source + i].a);

            var replacement = MakePrint("CityBikesVanWrap", print, width, height, 4);
            try { SetTextureMaps(_vanWrapMaterial, replacement); }
            catch { Object.Destroy(replacement); throw; }
            var previous = _vanWrapTexture;
            _vanWrapTexture = replacement;
            if (previous != null) Object.Destroy(previous);
        }

        if (_plainVanLetters != null)
        {
            // Keep the original three-panel proportions and mounting points.
            // Trucks use their own logo mesh and never inherit these changes.
            var logo = _logo!;
            if (language == StationSignLanguage.English)
                BuildLetterMesh(logo.GetPixels32(), logo.width, logo.height, _plainVanLetters);
            else
            {
                const int width = VanWrapLayout.SideWidth, rows = VanWrapLayout.SideHeight;
                int height = Math.Max(rows, width * logo.height / logo.width);
                var panel = new Color32[width * height];
                for (int y = 0; y < rows; ++y)
                    Array.Copy(letters, (VanWrapLayout.TypeHeight - rows + y) * VanWrapLayout.TypeWidth,
                        panel, ((height - rows) / 2 + y) * width, width);
                BuildLetterMesh(panel, width, height, _plainVanLetters);
            }
        }
        _vanLanguage = language;
    }

    private Mesh PlainVanLetters()
    {
        if (_plainVanLetters == null)
        {
            // Clone once so a language switch can update every fallback van in place.
            _plainVanLetters = Object.Instantiate(_letterMesh!);
            _plainVanLetters.hideFlags = HideFlags.HideAndDontSave;
            RefreshVanLettering();
        }
        return _plainVanLetters;
    }
}
