# Testing City Bikes in game

[Build the mod](../README.md#build-and-test) and install it with Cities II closed. Enable only one copy of City Bikes. Give the test city a separate save name and load that exact copy. Record the build, game version and simulation interval.

## What to check

Pick the checks that cover your change.

- **New station.** Place a station and inspect **Vehicles available**. A new station has shared stock even if the outdoor racks are empty. Reload the save and confirm the station keeps its fleet.
- **Rental.** Watch an actual pickup. Check the rider, fare and vehicle through an intermediate stop. The fare should be charged once. Check that the vehicle becomes available again after the journey ends and it parks.
- **Delivery.** Use **Fleet status → Follow a delivery vehicle** to cycle through active vans and trucks. Check that a lone truck is selectable. Each selection should start directly overhead, keep the map heading and allow manual rotation and zoom. Check the manifest at pickup and delivery. If space runs out, the remainder stays aboard. Save and reload with cargo and check that the same load survives.
- **Budget.** Compare a free ride and a paid ride with Unlimited Money off. Check rental income, fleet upkeep and station upkeep against the city budget. Station upkeep should be counted once.
- **Appearance.** Follow the [branding checks](BRANDING.md#in-game-verification) in motion and while paused.

## Verify a delivery from the journal

Enable **Record support diagnostics** before dispatch. Wait for a new tour to finish, then pause. Under the game's user data folder, open `ModsSettings/BikesharePrototype/service-state.json` and copy the current session ID. Recording starts a new session each time you enable it.

From the repository root in PowerShell, replace the example session ID with yours.

```powershell
$data = Join-Path $env:USERPROFILE 'AppData\LocalLow\Colossal Order\Cities Skylines II\ModsSettings\BikesharePrototype'
py CityBikes/verify_distribution.py "$data\distribution-events.jsonl" --session "<session-id>"
```

The verifier checks transfers already underway when recording started. Only tours that start and finish during the capture count toward its completed delivery target. Check for matching `bike_loaded` and `bike_delivered` events and account for any remaining cargo.

Compare simulation frames with successive service snapshots. If the simulation advances but the service stalls, inspect `Logs/CityBikes.log`. Branding and parking systems can keep running independently.

For missing rentals, enable **Trace missing rentals** alongside support diagnostics only while reproducing the issue. It adds work each tick. Turn recording off afterwards. Keep raw captures private and remove identifying details from any excerpts.
