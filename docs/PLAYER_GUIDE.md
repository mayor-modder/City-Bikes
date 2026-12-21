# City Bikes player guide

## Getting started

1. **Save a backup.** Before enabling City Bikes, save a separate copy of your city. Keep it if you want to play without the mod later.
2. **Place your first station.** Open **Roads → Parking Spaces** (the P tab) and choose one of six City Bikes stations. Make sure delivery vans can reach it from a local street.
3. **Open City Bikes.** Select the station to check **Vehicles available**. Let the simulation run, then select the bicycle icon in the upper-left toolbar. The **Rentals** chart counts pickups, including free rides.

## Borrowing and returning

### Why isn’t anyone renting?

People away from home can borrow a bike or scooter if the game picks it for their trip. Check **Vehicles available** at the station and try lowering the fare. Each vehicle seats one person. Groups traveling together don’t share a bike.

### Where do riders return bikes?

Riders can keep the same vehicle through stops at school, work or shops. Once the journey ends and the bike is parked at a rack or station, someone else can borrow it there. If the rider can’t find parking, City Bikes looks for a nearby rack or station with room.

### Why are the outdoor racks empty?

Stations store the shared fleet indoors. The outdoor racks are public parking. Check **Vehicles available** to see how many bikes and scooters people can borrow at that station.

## Stations and deliveries

**Fleet status** shows all shared vehicles in the city. **Rented** includes reservations and riders finishing their return. **Available** includes vehicles in transit between stations, so the number can exceed the sum shown at individual stations.

- Expand the empty-station count and select a station to visit it.
- Select **Follow a delivery vehicle** to watch a van or truck. Select it again to follow the next vehicle.
- Select a van or truck on the map to see its cargo and destination.

### When will an empty station get more bikes?

Empty stations get priority. By default, vans collect parked bikes and scooters between 01:00 and 05:00. Daytime deliveries start below 20% stock, or 30% at underground hubs. Vans carry up to 16 vehicles by default. Trucks can carry up to 120.

A delivery needs stock to collect, room at the destination and somewhere to stop. A van can serve a pedestrian street from a connected local road within a 200 m walk. If only two spaces are free, a van carrying seven bikes can leave two and take the other five elsewhere.

Change collection hours, vehicle limits and stock targets in **Options → City Bikes**. Select **Apply to this city** to save those changes.

### What if a delivery vehicle disappears?

A replacement can pick up the load where the vehicle disappeared. After six failed attempts, City Bikes pauses that pickup. Check road access, then select **Options → City Bikes → Apply to this city** to retry.

If there’s nowhere safe to stop at the pickup point for 24 consecutive in-game hours, the city loses those vehicles and stops paying for their upkeep. Restoring access resets the timer. A full destination can delay delivery without starting this timer.

## Fares and the city budget

Set **Rental fare** in the City Bikes dashboard and select **Apply fare**. The default is 2 per ride. Set it to 0 for free rides. Unlimited Money also makes rides free.

The fare affects new offers. Riders weigh the price against other ways to travel. Their household pays once at pickup, even if the rider makes several stops.

The charts show hourly pickups and income. The 24-hour and seven-day totals include the current hour so far.

### Is the service paying for itself?

**Operating budget** compares rental income with station and fleet upkeep. The city pays 2 per shared vehicle per in-game month. Construction costs are separate. The break-even fare estimates what each ride would have had to cost to cover last month’s expenses.

In the city budget, look for City Bikes under **Service Fees** for income and **Service Upkeeps** for expenses. The station figure estimates what your stations cost to maintain. It’s already included in city spending.

## Help

- [Suggest a translation](https://crowdin.com/project/city-bikes). City Bikes follows the game’s language and works offline.
- [Report a problem on GitHub](https://github.com/mayor-modder/City-Bikes/issues/new?template=city-bikes.yml). Include the game and mod versions, the station type and what happened.

**Issues are public.** Remove names, email addresses and personal paths from screenshots and logs. If you enable **Record support diagnostics**, turn it off after reproducing the issue. It writes local files under `ModsSettings/BikesharePrototype` in the game’s user data folder.
