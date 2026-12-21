# City Bikes agent guide

## Project

City Bikes adds bike and scooter sharing to Cities: Skylines II. Assembly, namespace and prefab identities use `BikesharePrototype` or `Bikeshareprototype`; preserve them for save compatibility.

The authoritative remote is `https://github.com/mayor-modder/City-Bikes.git` (`origin`). Before repository investigation, diagnosis, planning, branching, building or implementation, run `git fetch origin --prune` and inspect the refreshed branch/tip. If fetching fails, stop and report the baseline as unverified. Do not blindly pull a detached, dirty or user-owned checkout; identify the intended target and use an isolated worktree when needed.

Keep changes scoped and preserve CRLF in existing source files. Do not commit, push, publish, bump versions or change persistent identifiers without user authorization. Keep personal paths, credentials, runtime captures, backups and generated binaries out of Git.

## Gameplay constraints

- City Bikes variants of native bicycle-parking buildings provide finite shared fleets sized to building capacity. Shared available stock is separate from the native count of parked vehicles.
- Eligible nearby citizens can borrow away from home. Let vanilla routing choose whether to use an offered vehicle. Preserve destinations, trip purposes and native route costs; do not force paths or teleport citizens to increase uptake.
- New rentals use City Bike (native City Bicycle) or City Scoot (stand-up electric scooter), with black paint. Inspectors show renter/owner, station and rental status.
- Preserve the same vehicle through school, work, shopping and leisure stops. Release it for reuse only after verified journey completion and usable rack/station parking. Long-term private storage at home is not an intended return.
- Finished rentals can be reused where parked. Collect overnight, normally 01:00-05:00, with daytime shortage relief. Vans hold 16 vehicles and trucks hold 120. Dispatch a truck only from a station with more than 16 spaces, suitable road access and at least 17 confirmed pickups.
- Collection and delivery require physical vehicle arrival and conservative inventory transitions. Never fabricate stock, refund cargo merely because its van disappears, or dispatch to a deleted bike without a verified recovery location. Quarantine ambiguous credits for recovery.
- Native private bicycles must not consume shared-station parking. Support shared returns. Loading access must use connected local roads, not a nearby freeway under an elevated pedestrian area.

## Working in the source

Use [CityBikes](CityBikes/README.md) for the source map. The older `BikesharePrototype/` tree is archived. Read [Distribution](CityBikes/DISTRIBUTION.md) for service changes and [Branding](CityBikes/BRANDING.md) for artwork changes.

- Preserve custom prefab names, saved entities and backward readers. Check the schema in `CityBikesPersistence.cs` before changing serialization. Remap references and never allocate a second fleet on reload.
- Keep inventory accounting in the service layer and movement in the vehicle systems. Check registry bounds before native prefab lookup. Retry missing station prefabs safely.
- Preserve approved artwork positions. Check transparency, pavement bleed and occlusion on moving vehicles.
- Preserve the station and cargo capacity bars and the names City Bikes Distribution Van and City Bikes Distribution Truck.

The csproj excludes `ReturnedBikePool.cs`, `ProviderNativeQueryTraceSystem.cs` and `TruckContainerMaterials.cs`. Treat them as experiments, not active implementations. Diagnostic fault probes are opt-in; never arm them in the user's normal city.

## Build and verification

Follow [Build and test](README.md#build-and-test) from the project root. Run checks relevant to the change and report fresh results. Check the actual target framework and installed assemblies before relying on game APIs. The toolchain can override the project target.

Build into `CityBikes/artifacts/local-mods/BikesharePrototype`. Keep build output out of the live Mods directory.

## Installation and city safety

Install only with user authorization and while CS2 is closed:

```powershell
.\CityBikes\Install-Local.ps1 -Replace
```

The script backs up the previous local mod and verifies the installed DLL hash. Default destination is `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\City Bikes`. Never overwrite the running DLL. Preserve assembly/resource/prefab identities. Do not copy dependency assemblies from other mods or change unrelated mods.

Honor current session instructions before restarting the game. Explain progress and restarts. Before live tests, save a separate named backup and load that exact save rather than trusting Continue. Leave the final simulation state clear. Never trigger fault tests in a valuable city.

## Runtime diagnosis and acceptance

Prefer live CS2 MCP state and targeted inspection. Runtime files are under `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II`:

- `Logs/CityBikes.log`: service exceptions, pickup and movement observations.
- `ModsSettings/BikesharePrototype/service-state.json`: frame, session and inventory snapshots.
- `distribution-events.jsonl`, `observations.jsonl` in the mod settings directory: physical transfers and rental evidence. Filter by current session/run and use bounded tails.
- `branding-status.txt` in the mod settings directory: sign and logo state. Branding runs independently of the service.

Compare simulation frame progression with service snapshot progression across multiple snapshots. `RackReturnPathSystem` and branding can remain active when the main service has stopped. Fresh timestamps alone do not establish healthy rentals or collection.

For rental/distribution changes, verify advancing rental pickup/movement observations, physical `bike_loaded`/`bike_delivered` events, conserved fleet totals and absence of a global service-stop error. Check vehicle `Transform` availability before reading diagnostic positions. Preserve original errors when reporting fails, contain failures per tour and keep distribution retries from stopping rentals.

Report build, regression and live validation separately. Do not claim runtime recovery from old logs, an installed DLL or a successful build. Bound live tests and state what they exercised; a short new-tour test does not certify every route or historical cargo state.

## Working style

Use [the playtest checklist](CityBikes/PLAYTEST.md) for runtime verification. Current compiled source and fresh runtime evidence take precedence over old reports. Keep incident timelines out of standing instructions.

Give brief, regular updates with concrete evidence. Preserve the user's city and keep usage modest. Avoid open-ended audits, broad test campaigns and multiple agents for routine fixes.
