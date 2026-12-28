using System;
using Bikeshareprototype;

internal static class StationSignLanguageTests
{
    public static void Run(Action<bool, string> check)
    {
        foreach (var locale in new[]
            { "en-US", "da-DK", "sv-SE", "de-DE", "es-ES", "fr-FR", "it-IT", "ja-JP", "ko-KR", "nl-NL", "pl-PL", "pt-BR", "ru-RU", "zh-HANS", "zh-HANT" })
        {
            check(StationSignLanguage.Resolve(locale) == locale, $"Use the {locale} sign");
            check(StationSignLanguage.Resolve(locale.ToLowerInvariant()) == locale, $"Normalize resource case for {locale}");
        }

        check(StationSignLanguage.Resolve("zh-CN") == "zh-HANS" && StationSignLanguage.Resolve("zh-TW") == "zh-HANT",
            "Keep the two Chinese scripts distinct");
        check(StationSignLanguage.Resolve(null) == "en-US" && StationSignLanguage.Resolve("custom") == "en-US",
            "The default and unknown locales use the English sign");
        check(StationSignLanguage.Letter(42, 0) == 42 && StationSignLanguage.Letter(42, 255) == 255,
            "White lettering preserves the surrounding picture");
        check(StationSignLanguage.Letter(42, 128) == 149 && StationSignLanguage.Letter(255, 128) == 255,
            "Antialiased edges have the same coverage as the typeset caption");
    }
}
