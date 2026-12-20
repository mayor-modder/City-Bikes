using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace Bikeshareprototype;

internal static class CityBikesLocale
{
    private static readonly Dictionary<string,Dictionary<string,string>> Cache = new(StringComparer.OrdinalIgnoreCase);

    // Maintainers sync approved Crowdin edits into the bundled translations before building.
    // Missing keys retain their English text. The game never contacts Crowdin.
    private static Dictionary<string,string> Read(string locale)
    {
        var id = StationSignLanguage.Resolve(locale);
        if (Cache.TryGetValue(id, out var saved)) return saved;
        var result = new Dictionary<string,string>();
        if (id != StationSignLanguage.English)
        {
            try
            {
                using var stream = typeof(CityBikesLocale).Assembly.GetManifestResourceStream(
                    "Bikeshareprototype.Locale." + id + ".json");
                if (stream != null)
                {
                    using var reader = new StreamReader(stream);
                    var values = JsonConvert.DeserializeObject<Dictionary<string,string>>(reader.ReadToEnd());
                    if (values != null)
                        foreach (var pair in values)
                            if (!string.IsNullOrWhiteSpace(pair.Value)) result[pair.Key] = pair.Value;
                }
            }
            catch (Exception ex)
            {
                Mod.Log.Warn("City Bikes translation unavailable for " + id + ": " + ex.Message);
            }
        }
        return Cache[id] = result;
    }

    public static string Text(string locale, string key, string fallback) =>
        Read(locale).TryGetValue(key, out var value) ? value : fallback;

    public static string Panel(string locale)
    {
        var ui = new Dictionary<string,string>();
        foreach (var entry in Read(locale))
            if (entry.Key.StartsWith("ui.", StringComparison.Ordinal) ||
                entry.Key.StartsWith("state.", StringComparison.Ordinal) ||
                entry.Key.StartsWith("inspector.", StringComparison.Ordinal))
                ui[entry.Key] = entry.Value;
        return JsonConvert.SerializeObject(ui);
    }
}
