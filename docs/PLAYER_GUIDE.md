# City Bikes player guide

## Getting started

1. **Place your first station.** Open **Roads → Parking Spaces** (the P tab) and choose one of six City Bikes stations. Make sure delivery vans can reach it from a local street.
2. **Open City Bikes.** Select the station to check **Vehicles available**. Let the simulation run, then select the bicycle icon in the upper-left toolbar. The **Rentals** chart counts pickups, including free rides.

## Borrowing and returning

### Why isn’t anyone renting?

People away from home can borrow a bike or scooter if the game picks it for their trip. Check **Vehicles available** at the station and try lowering the fare. Each vehicle seats one person. Groups traveling together don’t share a bike.

### Where do riders return bikes?

Riders can keep the same vehicle through stops at school, work or shops. Once the journey ends and the bike is parked at a rack or station, someone else can borrow it there. If the rider can’t find parking, City Bikes looks for a nearby rack or station with room.

### Why are the outdoor racks empty?

Stations store the shared fleet indoors. The outdoor racks are public parking. Select a station to see:

- **Vehicles available** — bikes and scooters you can borrow here now.
- **Vehicles on the way** — bikes and scooters loaded for delivery to this station.
- **Rentals in the last 24 hours** — trips that started here. In older cities, counting starts when you first load the city after updating.

## Stations and deliveries

**Fleet status** shows all shared vehicles in the city. **Rented** includes reservations and riders finishing their return. **Available** includes vehicles in transit between stations, so the number can exceed the sum shown at individual stations.

City Bikes opens inspectors without moving the camera.

- On a rented bike or scooter, click **Renter** or **Home station** to inspect the rider or station.
- Expand the empty-station count and select a station to check its stock and incoming deliveries.
- Select **Follow a delivery vehicle** to watch a van or truck. Select it again to follow the next vehicle.
- Select a van or truck to see its cargo. Click the destination to inspect the station.

### When will an empty station get more bikes?

Empty stations get priority. By default, vans collect parked bikes and scooters between 01:00 and 05:00. Daytime deliveries start below 20% stock, or 30% at underground hubs. Vans carry up to 16 vehicles by default. Trucks can carry up to 120.

A delivery needs stock to collect, room at the destination and somewhere to stop. A van can serve a pedestrian street from a connected local road within a 200 m walk. If only two spaces are free, a van carrying seven bikes can leave two and take the other five elsewhere.

In **Options → City Bikes**, turn on **Advanced settings** to change collection hours, vehicle limits and stock targets. Select **Apply to this city** when you’re done. Hiding the controls leaves your settings in place.

**Reset to defaults** restores lending and delivery settings for this city once you confirm. You don’t need to click Apply. Your fare, fleet and diagnostic preferences stay the same.

### What if a delivery vehicle disappears?

A replacement can pick up the load where the vehicle disappeared. After six failed attempts, City Bikes pauses that pickup. Check road access, then select **Options → City Bikes → Advanced settings → Apply to this city** to retry.

If there’s nowhere safe to stop at the pickup point for 24 consecutive in-game hours, the city loses those vehicles and stops paying for their upkeep. Restoring access resets the timer. A full destination can delay delivery without starting this timer.

## Fares and the city budget

Set **Rental fare** in the City Bikes dashboard and select **Apply fare**. The default is 2 per ride. Set it to 0 for free rides. The fare still applies with Unlimited Money turned on.

The fare affects new offers. Riders weigh the price against other ways to travel. Their household pays once at pickup, even if the rider makes several stops.

The charts show hourly pickups and income. The 24-hour and seven-day totals include the current hour so far.

### Is the service paying for itself?

**Operating budget** compares rental income with station and fleet upkeep. The city pays 2 per shared vehicle per in-game month. Construction costs are separate. The break-even fare estimates what each ride would have had to cost to cover last month’s expenses.

In the city budget, look for City Bikes under **Service Fees** for income and **Service Upkeeps** for expenses. The station figure estimates what your stations cost to maintain. It’s already included in city spending.

## Help

### How do I uninstall City Bikes?

**Save a backup first.** With City Bikes still enabled, choose **Options → City Bikes → Prepare for uninstall** and confirm. Resume the simulation and open the City Bikes panel to follow progress. Cleanup removes the stations and idle vehicles. Riders without a bike of their own can keep their rental.

When the panel says cleanup is complete, **save under a new name**. Exit the game, disable City Bikes and load the new save. If cleanup fails, keep the mod enabled and reload your backup. Repeat the process for each city you want to keep playing without City Bikes.

### Where can I get help?

- [Suggest a translation](https://crowdin.com/project/city-bikes). City Bikes follows the game’s language and works offline. For Danish, Dutch or Swedish, enable the corresponding language mod and select the language in the game settings.
- [Report a problem on GitHub](https://github.com/mayor-modder/City-Bikes/issues/new?template=city-bikes.yml). Include the game and mod versions, the station type and what happened.

**Issues are public.** Remove names, email addresses and personal paths from screenshots and logs. If you enable **Record support diagnostics** under **Advanced settings**, turn it off after reproducing the issue. It writes local files under `ModsSettings/BikesharePrototype` in the game’s user data folder.
