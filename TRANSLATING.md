# City Bikes translations

Version 1.0.0 ships the original English text and 11 AI-generated interface translations. Those translations are unreviewed. A full progress bar means that strings have translations. Approval is a separate step.

## For contributors

1. Open [City Bikes on Crowdin](https://crowdin.com/project/city-bikes). If you need an invitation, [request access on GitHub](https://github.com/mayor-modder/City-Bikes/issues/new?title=Translation%20access) and name the language you want to improve. Keep email addresses out of public issues.
2. Select your language and open `CityBikes.json`. Suggest a translation, vote for a good suggestion or leave a comment for context.
3. A proofreader approves the wording in Crowdin. The next sync brings approved changes into the source for a future mod update.

- Keep City Bikes as the mod name. The artwork on station signs is maintained separately.
- Keep every placeholder exactly as written, including the braces. Move it to suit the sentence. Use a short label followed by a number if a noun would need several plural forms.
- The station count means vehicles people can borrow there now. The citywide count also includes vehicles in transit. Reserved vehicles count as rented.
- A collection is a pickup by a service vehicle. A rental starts when a rider picks up a bike or scooter. Recovery means retrieving cargo after losing a delivery vehicle.
- Check that the menu labels fit and match the terms used in the game. Report clipping with the language and screen resolution.

## Accepting corrections

Invite contributors as translators for their language from [Members](https://crowdin.com/project/city-bikes/members). A project owner or proofreader can review competing suggestions and approve the one that should ship. Unreviewed suggestions stay in Crowdin.

Run the following commands from the repository root with Node.js 22 or later and the [Crowdin CLI](https://crowdin.github.io/crowdin-cli/). Set `CROWDIN_PROJECT_ID` and `CROWDIN_PERSONAL_TOKEN` in the environment for the CLI. Keep credentials out of the repository.

```powershell
node sync-translations.mjs --preview
node sync-translations.mjs
git diff -- CityBikes/Locales
node check-locales.mjs
node --experimental-vm-modules --test CityBikes/UI/*.test.mjs tests/translations.test.mjs
```

Preview lists affected keys. The second command downloads the latest approvals again, validates the entire batch and replaces only the approved keys. Review the diff before committing. If one German label is approved, every other German label keeps its existing translation. Neither command uploads files or changes approvals.

The script uses a fresh temporary directory and combines [`--export-only-approved` and `--skip-untranslated-strings`](https://crowdin.github.io/crowdin-cli/commands/crowdin-download). Using only the first flag would fill unapproved entries with English. The importer maps the export folders to game locales, including `zh-CN` to `zh-HANS` and `zh-TW` to `zh-HANT`. Keep the checked-in translations when Crowdin has no new approvals. Never replace them with a full project export during a routine sync.

## Maintaining the English source

Use stable keys in `CityBikes/Locales/en-US/CityBikes.json`. Keep the English fallback at the call site in sync. Never translate save data, identifiers or the prefab names. Use the existing Crowdin file's Update action for changed English text. Avoid reimporting draft translations over contributor work.

The catalog checks reject unknown keys, unsupported locales, blank translations, markup and broken placeholders. Keep the bundled catalogs complete. Missing text falls back to English at runtime. Test a live language switch in settings, the budget, the station inspector and the City Bikes panel before release.

The mod reads embedded resources only. It does not contact Crowdin. Dynamic support diagnostics, custom vehicle names and sign artwork are outside this catalog.
