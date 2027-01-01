# City Bikes source

Start with the [player guide](../docs/PLAYER_GUIDE.md) or [build instructions](../README.md#build-and-test). The assembly name `BikesharePrototype` is part of the save format. This directory contains the active mod.

| To change | Start here |
| --- | --- |
| System registration and update order | `Mod.cs` |
| Station variants and menu entries | `CityBikesStationCatalog.cs`, `BikeshareStationPrefabSystem.cs` |
| Rider eligibility and offers | `BikeProviderSystem.cs`, `ProviderLease.cs`, `ProviderStation.cs` |
| Fleet counts and saves | `ProviderInventory.cs`, `ProviderFleetBook.cs`, `CityBikesPersistence.cs` |
| Parking and returns | `RackReturnPathSystem.cs`, `RackReturnParking.cs`, `ReturnedBikeService.cs` |
| Dispatch and delivery | [Distribution](DISTRIBUTION.md), `DistributionService.cs`, `DistributionVanSystem.cs` |
| Fares and upkeep | `BikeshareEconomy.cs`, `CityBikesEconomics.cs` |
| Dashboard and inspectors | `CityBikesPanelUISystem.cs`, `BikeInventorySection.cs`, `SharedRentalSection.cs`, `UI/CityBikes.mjs` |
| Interface text | [Translation guide](../TRANSLATING.md), `Locales/` |
| Signs and vehicles | [Branding](BRANDING.md), `CityBikesBrandingSystem.cs`, `CityBikesPaintSystem.cs`, `TruckContainerBranding.cs` |

The three sidewalk stations use custom docks and kiosks. The six storage buildings and hubs inherit native models and footprints. Keep their saved prefab IDs stable, especially `BikesharePrototype_UndergroundStation` for `BicycleParkingHall03`.

Many service files define parts of `BikeshareProbeSystem`. Check `CityBikes.csproj` for files excluded from the build. Use the [playtest checklist](PLAYTEST.md) to verify changes in a separate save.
