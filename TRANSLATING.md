# City Bikes translations

City Bikes supports the 12 base game languages plus Danish, Dutch and Swedish through language mods. The initial translations from English were AI-generated. You can suggest corrections even when Crowdin shows **100% translated**.

## Suggest a correction

1. Open the [public City Bikes project on Crowdin](https://crowdin.com/project/city-bikes), sign in and choose your language.
2. If you see **Join**, select it to [request access to that language](https://support.crowdin.com/for-translators/). You can track your request under **Projects → Pending** while the project team reviews it.
3. Open `CityBikes.json` and find the text you want to improve. Submit your wording, vote for an existing suggestion or leave a comment explaining the problem.

A proofreader reviews suggestions in Crowdin. Approved corrections reach players in a future mod update.

## Writing tips

- Keep City Bikes as the mod name. Suggest the local service name in `Artwork.json` on one line. We fit the lettering to signs and delivery vehicles by hand.
- Keep placeholders such as `{count}` and `{capacity}` exactly as written, including the braces. You can move them to suit the sentence. Use a short label followed by a number if a noun would need several plural forms.
- The station count means vehicles people can borrow there now. The citywide count also includes vehicles in transit. Reserved vehicles count as rented.
- A collection is a pickup by a service vehicle. A rental starts when a rider picks up a bike or scooter. Recovery means retrieving cargo after losing a delivery vehicle.
- Check that the menu labels fit and match the terms used in the game. Report clipping with the language and screen resolution.

## For maintainers

Approve language requests in Crowdin so contributors can suggest edits. A proofreader or project owner must approve the wording separately.

### Import approved corrections

Run the following commands from the repository root with Node.js 22 or later and the [Crowdin CLI](https://crowdin.github.io/crowdin-cli/). Set `CROWDIN_PROJECT_ID` and `CROWDIN_PERSONAL_TOKEN` in the environment for the CLI. Keep credentials out of the repository.

```powershell
node sync-translations.mjs --preview
node sync-translations.mjs
git diff -- CityBikes/Locales
node check-locales.mjs
node --experimental-vm-modules --test CityBikes/UI/*.test.mjs tests/translations.test.mjs
```

Review the preview before importing. The second command downloads approvals again, validates the batch and updates only approved keys. Neither command uploads files or changes approvals.

The script uses a fresh temporary directory and combines [`--export-only-approved` and `--skip-untranslated-strings`](https://crowdin.github.io/crowdin-cli/commands/crowdin-download). Using only the first flag would fill unapproved entries with English. The importer maps the export folders to game locales, including `zh-CN` to `zh-HANS` and `zh-TW` to `zh-HANT`. Keep the checked-in translations when Crowdin has no new approvals. Never replace them with a full project export during a routine sync.

## Maintaining the English source

Use stable keys in `CityBikes/Locales/en-US/CityBikes.json`. Keep the English fallback at the call site in sync. Never translate save data, identifiers or the prefab names. Use the existing Crowdin file's Update action for changed English text. Avoid reimporting draft translations over contributor work.

The catalog checks reject unknown keys, unsupported locales, blank translations, markup and broken placeholders. Keep the bundled catalogs complete. Missing text falls back to English at runtime. Test a live language switch in settings, the budget, the station inspector and the City Bikes panel before release.

The mod reads embedded resources only. It does not contact Crowdin. Dynamic support diagnostics, custom vehicle names and sign artwork are outside this catalog.
