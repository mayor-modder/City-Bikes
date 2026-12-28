# Testing City Bikes in game

[Build the mod](../README.md#build-and-test) and install it with Cities II closed. Enable only one copy of City Bikes. Give the test city a separate save name and load that exact copy. Record the build, game version and simulation interval.

## Vanilla test city

Use this city to compare the same trips with and without City Bikes. Keep regular gameplay saves and playsets separate.

### Build the baseline once

1. Record the active playset and game version. Create an empty playset, restart and verify that no code mods or custom assets loaded. Use a base game map with no DLC requirements. Turn on Unlock All.
2. Build housing, shops, a school and workplaces on opposite sides of a river or arterial. Connect them with a walking and cycling route and a bus line. Leave space for a small station by the shops and a large hub near the bus stop. Give both sites local street access. Add a vanilla bike rack at the far end of the route.
3. Let the city grow until residents make regular trips between the two areas. Check that buses, pedestrians and private bikes are moving. Fix disconnected paths or blocked streets before testing.
4. Pause before the morning commute. Save as **Bike QA Base** and keep it free of City Bikes buildings. Record the map, population and time. Use Load Game to make a separate **Bike QA Run** copy for each trial.

### Compare two runs

- **Control.** With the empty playset, run the copy for two in-game hours. Record the time and action for any crash or simulation stall. Check that the copy saves and reloads.
- **City Bikes only.** Duplicate the empty playset and enable exactly one copy of City Bikes. Restart and verify the version. Start from a fresh copy of the same baseline, place the two stations and repeat the same interval at the same speed. Check pickups, returns and fare income. Record starting and ending stock. If no trip finishes, mark returns untested.
- **Delivery and removal.** Save the populated network separately as **Bike QA Network**. Use copies for the delivery and uninstall checks below. A quiet station with no delivery request cannot verify dispatch. For the cleaned save, restart with the empty playset.
- **If a crash occurs**, keep the logs before restarting. Repeat the same action from a fresh copy with the same playset. Compare the control before attributing the crash to City Bikes. Record any step that only exists with the mod enabled.
- **Finish.** Restore the original playset and diagnostic preferences. Keep the base and network saves separate. Recheck the baseline after a game update.

## What to check

Pick the checks that cover your change.

- **New station.** Place a station and inspect **Vehicles available**. A new station has shared stock even if the outdoor racks are empty. Reload the save and confirm the station keeps its fleet.
- **Rental.** Watch an actual pickup. Check the rider, fare and vehicle through an intermediate stop. The fare should be charged once. Check that the vehicle becomes available again after the journey ends and it parks.
- **Delivery.** Use **Fleet status → Follow a delivery vehicle** to cycle through active vans and trucks. Check that a lone truck is selectable. Each selection should start directly overhead, keep the map heading and allow manual rotation and zoom. Check the manifest at pickup and delivery. If space runs out, the remainder stays aboard. Save and reload with cargo and check that the same load survives.
- **Budget.** Compare free and paid rides with Unlimited Money both on and off. Check that the fare affects route choice and that households pay once at pickup. With Unlimited Money on, use receipts instead of the displayed treasury balance. Check rental income, fleet upkeep and station upkeep against the city budget. Station upkeep should be counted once.
- **Appearance.** Follow the [branding checks](BRANDING.md#in-game-verification) in motion and while paused.

## Settings

1. Check that only **Advanced settings**, **Reset to defaults** and **Prepare for uninstall** appear initially. Reset and removal should be disabled at the main menu.
2. In the test city, enable advanced settings and change the round trip to 5,000 m. Hide and show the controls. Check that the edit survived, then apply it and let the simulation run.
3. Cancel a reset and check that the value stays at 5,000 m. Confirm a reset with advanced settings hidden. Resume, save a separate copy and reload it. Check for 2,500 m, lending and collection enabled, and unchanged fare and diagnostic preferences.

## Prepare for uninstall

1. Load a disposable copy with active rentals, a loaded truck, an empty van and at least one private bike. Record the locations of a shared station and an ordinary bike garage.
2. Open **Options → City Bikes → Prepare for uninstall** and cancel. Check that nothing changed. Reopen it and confirm removal. Close Options and resume the simulation. Check the City Bikes panel for progress. Check that dispatch and new offers stop. Verify that riders without a private bike can keep their active rental and continue their trip. If a rider leaves town while parked bikes are being cleared, check that cleanup finishes without reclaiming the bike.
3. Check that private bikes, the ordinary garage and unrelated trips survive. Verify all six station types, idle shared vehicles, trucks, trailers and temporary loading points are gone. If cleanup stalls or reports a problem, keep the mod enabled and reload the backup.
4. Only after the completion message, save under another name and exit. Disable City Bikes and load the cleaned save. Run the simulation and check the former sites, traffic and logs for checkerboard objects, stranded vehicles and missing assets.
5. Exit, re-enable City Bikes and reload the original test copy. Verify that removal does not restart and rentals still work.

## Verify a delivery from the journal

Under **Options → City Bikes → Advanced settings**, enable **Record support diagnostics** before dispatch. Wait for a new tour to finish, then pause. Under the game's user data folder, open `ModsSettings/BikesharePrototype/service-state.json` and copy the current session ID. Recording starts a new session each time you enable it.

From the repository root in PowerShell, replace the example session ID with yours.

```powershell
$data = Join-Path $env:USERPROFILE 'AppData\LocalLow\Colossal Order\Cities Skylines II\ModsSettings\BikesharePrototype'
py CityBikes/verify_distribution.py "$data\distribution-events.jsonl" --session "<session-id>"
```

The verifier checks transfers already underway when recording started. Only tours that start and finish during the capture count toward its completed delivery target. Check for matching `bike_loaded` and `bike_delivered` events and account for any remaining cargo.

Compare simulation frames with successive service snapshots. If the simulation advances but the service stalls, inspect `Logs/CityBikes.log`. Branding and parking systems can keep running independently.

For missing rentals, enable **Trace missing rentals** alongside support diagnostics only while reproducing the issue. It adds work each tick. Turn recording off afterwards. Keep raw captures private and remove identifying details from any excerpts.
