# City Bikes player guide

## Getting started

Back up your city before enabling City Bikes. Keep only one copy of the mod active. If you update a local installation, close the game and replace the previous City Bikes folder. Keep the original backup if you might want to play without the mod. Saved cities with custom stations depend on City Bikes.

Choose one of the six City Bikes storage buildings or hubs in the bicycle facilities menu. Place it near a walking route, connect it to the bicycle network and give it local-road access for collection vehicles.

The three storage sheds have wall signs beside their doors. The three hubs have freestanding signs clear of their entrances. Station signs use your game's interface language. Changing the language updates the signs at existing stations within a few seconds. If a language has no sign, stations use English.

Select a station to see **Vehicles available**. This counts shared stock and completed rentals available to borrow there. The public bicycle parking count describes the outdoor racks. A rider can borrow a City Bike or City Scoot away from home and keep it through school, work, shopping and leisure stops. The game chooses whether the rider takes the offered vehicle.

If a trip ends without a parking spot, City Bikes looks for a nearby rack or an open space at a City Bikes garage. The rider keeps the same vehicle and pays only once. If the game removes a rider mid-trip, the bike stays rented until it is empty and the service can verify legal parking.

A rental finishes once the rider completes the journey and parks at a usable rack or station. Another rider can then reuse it. If a finished rental has no reachable local-road loading point, the service can return it to its supplying station as soon as that station has space. This moves the existing bike's fleet credit after the parked vehicle is removed.

## Keeping stations stocked

Select the bicycle icon in the upper-left toolbar. **Fleet status** shows the total, rented and available vehicles. Rented includes reservations. Available includes vehicles in transit between stations. Expand the empty-station count and select a station to move the camera there.

Collection vehicles move bikes and scooters between racks and stations. Vans hold 16 vehicles by default. A larger reserved pickup can use a truck that holds up to 120. Overnight collection runs from 01:00 to 05:00 by default. Daytime relief prioritizes empty stations. It starts below 20% stock for most stations and 30% for underground hubs. Daytime refills to those hubs carry up to 60 vehicles per trip.

Select a van or truck to see its cargo and destination. If only two docks are open when it arrives with seven vehicles, it can leave two and carry the remaining five to another station. Full stations can make a delivery wait.

Vans can serve a pedestrian street from a connected local road within a 200 m walk. The handoff happens when the van reaches its stop. A station with no usable stop can also be restocked from existing fleet credits when the game removes shared vehicles. If no credits or free docks are available, it has to wait.

### Stranded loads

If a loaded van disappears, a replacement must reach the last verified pickup point to collect the load. When that point has no safe stopping place for **24 consecutive in-game hours**, City Bikes retires the stranded bikes and scooters from the fleet. They stop costing upkeep. No replacement stock appears. Restoring access before the deadline resets the clock. Saving and loading preserves the elapsed time. A lack of free docks alone never starts the clock.

Failed trips wait progressively longer before trying again. After six failed attempts, the service pauses that recovery. Check the pickup road and station connections, then select **Options > City Bikes > Apply to this city** to try again.

## Opening an older city

Let the simulation run after loading. Cities with hundreds of thousands of old markers may need ten or more in-game minutes. City Bikes automatically removes unused loading points, recovery markers and route helpers in small batches. Active trips and cargo keep their markers. Save normally to keep the cleanup. If you save partway through, the remaining markers will be checked the next time you play.

## Rental fares

Select the bicycle icon in the upper-left toolbar to open **City Bikes**. Set the citywide **Rental fare** and select **Apply fare**. The default is ₡2 per rental, and ₡0 makes rentals free. A rider’s household pays once when the rider first collects a bike or scooter. Rentals are free while Unlimited Money is active. Changing the fare applies to new offers. Citizens weigh the quoted fare against the cost of other ways to reach the same destination.

The hourly charts show successful pickups and the fares collected. The tables summarize the last 24 in-game hours and seven in-game days, including the current hour to date. Existing cities start recording hourly activity when the update runs. Monthly operating figures from the save are available when you open the panel.

Stations have construction costs and native upkeep. The city also pays ₡2 per shared vehicle per simulation month. The **Operating budget** shows rental receipts, fleet upkeep, the estimated share of Roads upkeep and the net result. The break-even estimate uses the previous complete month’s costs and pickups. Construction is a separate investment.

In the city budget, look under **Service Fees** for City Bikes rentals and **Service Upkeeps** for fleet maintenance and estimated station upkeep. The station figure is part of existing Roads upkeep. The city pays it once.

Each shared vehicle seats one rider. Citizens already travelling together keep their group trip and use their usual travel options.

Use **Options > City Bikes** to adjust collection hours, vehicle limits and stock targets. Choose **Apply to this city** to save your changes. To investigate a stalled delivery, check local road access at both ends and free capacity at the receiving station.

## Languages and corrections

City Bikes follows the game's interface language. English is the original. The 11 other interface translations in 1.0.0 were generated with AI and are awaiting human review. All text is included in the mod. Changing language takes no network connection.

To suggest a correction, sign in to [City Bikes on Crowdin](https://crowdin.com/project/city-bikes) and choose your language. If Crowdin shows **Join**, select it and wait for the project team to approve your request. Open `CityBikes.json` to suggest wording, even for text marked as translated. Approved edits appear in a future mod update.

## Reporting an issue

Include the game and mod versions, the station type and what you did just before the problem. **Record support diagnostics** is optional and off by default. It writes local files under `ModsSettings/BikesharePrototype` in the game's user data folder. Check diagnostic files for private city information before sharing them. Turn recording off after reproducing the issue.
