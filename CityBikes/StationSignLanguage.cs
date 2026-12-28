using System;

namespace Bikeshareprototype;

internal static class StationSignLanguage
{
    public const string English = "en-US";
    private static readonly string[] Supported =
    {
        English, "da-DK", "sv-SE", "de-DE", "es-ES", "fr-FR", "it-IT", "ja-JP", "ko-KR", "nl-NL", "pl-PL",
        "pt-BR", "ru-RU", "zh-HANS", "zh-HANT"
    };

    // Only choose known embedded filenames, even if another mod adds a locale.
    public static string Resolve(string? locale)
    {
        foreach (var id in Supported)
            if (string.Equals(id, locale, StringComparison.OrdinalIgnoreCase)) return id;
        if (string.Equals(locale, "zh-TW", StringComparison.OrdinalIgnoreCase)) return "zh-HANT";
        if (string.Equals(locale, "zh-CN", StringComparison.OrdinalIgnoreCase)) return "zh-HANS";
        return English;
    }

    // The caption contains only white type. Blend using its coverage in sRGB.
    public static byte Letter(byte backdrop, byte coverage) =>
        (byte)(backdrop + ((255 - backdrop) * coverage + 127) / 255);
}
