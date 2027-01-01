# City Bikes

City Bikes brings shared bicycles and scooters to Cities: Skylines II.

## Getting started

Subscribe on [Paradox Mods](https://mods.paradoxplaza.com/mods/173041/Windows) and enable City Bikes in your playset. To remove City Bikes later, [prepare your save](docs/PLAYER_GUIDE.md#how-do-i-uninstall-city-bikes) before disabling the mod.

1. **Place a station.** Open **Roads → Parking Spaces** (the P tab) and choose a City Bikes station. Sidewalk stations fit along the curb and hold 5, 15 or 30 vehicles. Storage buildings and hubs need a lot. Make sure delivery vans can reach the station from a local street.
2. **Set the fare.** Select the bicycle icon in the upper-left toolbar. Set a citywide fare or make rides free.
3. **Follow the fleet.** Vans and trucks refill busy stations. Expand the list under **Fleet status** and select an empty station to see how many vehicles are on the way.

The [player guide](docs/PLAYER_GUIDE.md) explains how fares work, how vans restock stations and what to do if a delivery stalls. [Report a problem](https://github.com/mayor-modder/City-Bikes/issues/new?template=city-bikes.yml) or read the [changelog](CHANGELOG.md).

## Translations

City Bikes follows the game’s interface language, including Danish, Dutch and Swedish with the corresponding language mods. [Suggest a translation on Crowdin](https://crowdin.com/project/city-bikes) or read the [translation guide](TRANSLATING.md).

## License

City Bikes code and original artwork, including the logo, sign, station icons and listing thumbnail, are covered by the [MIT License](LICENSE). The toolbar icon has a [separate Apache 2.0 license](CityBikes/UI/material-icons.LICENSE.txt). City Bikes uses the models from the installed game. See the [artwork notes](docs/ARTWORK.md).

## Contributing

Work in `CityBikes/`. The [source map](CityBikes/README.md) lists the files for each feature. The `BikesharePrototype/` tree is archived.

## Build and test

On Windows, set up the Cities: Skylines II modding toolchain, .NET 8 SDK, Python and Node.js 22 or later. The build imports the game tools from `CSII_TOOLPATH`. Run these commands in PowerShell from the repository root. You don’t need Crowdin credentials.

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

The build writes to `CityBikes/artifacts/local-mods/BikesharePrototype`. To test locally, close Cities II and run `.\CityBikes\Install-Local.ps1 -Replace`. The installer backs up the previous local build and checks the installed DLL. Enable only one copy of the mod. Follow the [playtest checklist](CityBikes/PLAYTEST.md) on a separate save.

## Preparing a local candidate

1. Run `.\CityBikes\Prepare-Release.ps1`. It snapshots the source, builds a package under `CityBikes/artifacts/release` and prints a stage ID.
2. With the game closed, install the staged **City Bikes** folder and test that copy.
3. Run `.\CityBikes\Prepare-Release.ps1 -Archive -StageId <stage-id>` with the printed ID. This verifies the license and hashes and archives the tested files locally without publishing.
