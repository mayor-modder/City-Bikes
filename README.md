# City Bikes

City Bikes adds a shared bicycle and scooter service to Cities: Skylines II. Place one of six stations, set a citywide rental fare and follow the fleet on the map. The game chooses riders' routes. Vans and trucks move vehicles between stations and collect them from racks.

## Getting started

City Bikes 1.0.0 is built for Cities: Skylines II 1.7.0f1. Back up your city before placing your first station so you have a save you can play without the mod.

Choose your first station from the **Parking Facilities** menu. Place it near a busy footpath and a bike route, with access to a local street for delivery vans. Select the bicycle icon in the upper-left toolbar to set the fare and track rentals.

The [player guide](docs/PLAYER_GUIDE.md) explains how fares work, how vans restock stations and what to do if a delivery stalls. See the [changelog](CHANGELOG.md) for what’s included in 1.0.0.

## Translations

City Bikes follows the game's interface language. Version 1.0.0 includes English and 11 AI-generated translations awaiting human review. Choose your language in the [public Crowdin project](https://crowdin.com/project/city-bikes) to suggest a correction. The [translation guide](TRANSLATING.md) explains how to join, suggest edits and bring approved changes into the next build.

## License

City Bikes code and original artwork, including the logo, sign, station icons and listing thumbnail, are covered by the [MIT License](LICENSE). The toolbar icon has a [separate Apache 2.0 license](CityBikes/UI/material-icons.LICENSE.txt). City Bikes uses the models from the installed game. See the [artwork notes](docs/ARTWORK.md).

## Layout

- `CityBikes/`: mod source, branding assets, UI, build and local install script.
- `CityBikes.Tests/`: C# inventory, routing and recovery regression harness. The sibling `BikesharePrototype/` and `BikesharePrototype.Tests/` trees are historical.
- `tests/`: Python evidence and lifecycle tests and PowerShell installer checks.
- `docs/superpowers/`: design and implementation notes.

## Build and test

Use the configured Cities: Skylines II modding toolchain, Python and Node.js 22 or later. Building from the checked-in catalogs requires no Crowdin credentials.

```powershell
dotnet build CityBikes/CityBikes.csproj -c Release --maxcpucount:1
dotnet run --project CityBikes.Tests/CityBikes.Tests.csproj -c Release
py -m unittest discover -s tests -v
node check-locales.mjs
node --experimental-vm-modules --test CityBikes/UI/*.test.mjs tests/translations.test.mjs
.\tests\Test-LocalBuildFiles.ps1
.\tests\Test-InstallNaming.ps1
.\tests\Test-ReleaseFiles.ps1
```

Build output stays under `CityBikes/artifacts/local-mods/BikesharePrototype`. Close CS2 before explicitly running `CityBikes/Install-Local.ps1 -Replace`. Moving this source project does not change the installed mod or saved cities.

## Preparing a local candidate

After a public Release build, run `.\CityBikes\Prepare-Release.ps1`. It snapshots the source, builds a fresh package under `CityBikes/artifacts/release`, checks metadata and build paths, and writes separate source and package manifests. Install the staged `City Bikes` folder with the game closed and test it on a separate city copy. Run `.\CityBikes\Prepare-Release.ps1 -Archive -StageId <stage-id>` with the ID printed at staging. This checks the license and file hashes and packages those same files locally. It does not contact a publishing service. See [distribution](CityBikes/DISTRIBUTION.md) for the event checks and [artwork](docs/ARTWORK.md) for attribution.
