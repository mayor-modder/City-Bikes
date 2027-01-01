# City Bikes changelog

## 1.4.0

### Sidewalk stations

Open **Roads → Parking Spaces** and choose a sidewalk station with 5, 15 or 30 spaces. Place it along the curb without taking up a building lot. The docks follow the slope and curve of the street, and built-in lights illuminate the station at night.

## 1.3.0

### Station activity

Select a station to see how many bikes and scooters are on the way and how many rentals started there in the last 24 hours. In existing cities, each station starts counting rentals when you first load the city after updating.

### Keep following a ride

Select a rented bike or scooter to inspect its rider or home station. From a van or truck, you can inspect its destination.

Choosing an empty station from the dashboard now closes the dashboard and opens the station’s details without moving the camera.

### Fares with Unlimited Money

City Bikes now uses your fare even when Unlimited Money is on. If you want rides to stay free, set the fare to ₡0.

### Danish and Swedish

City Bikes now follows the game’s language when you play in Danish or Swedish. Station signs, vans and trucks use the local name too. The lettering on delivery vehicles has been adjusted in all 15 languages.

## 1.2.0

### Removing City Bikes from a save

You can now remove City Bikes from a city you want to keep playing. Make a backup, then choose **Options → City Bikes → Prepare for uninstall**. Keep the simulation running. When the City Bikes panel says cleanup is complete, save under a new name, exit the game and disable the mod.

### Simpler settings

Open **Advanced settings** to adjust lending and deliveries. **Reset to defaults** restores those settings for the current city without changing your fare, fleet or diagnostic preferences.

### Dutch support

If you play in Dutch with Dutch Localization, City Bikes now speaks Dutch too, including the station signs and delivery vehicles.

## 1.1.0

### Fewer empty stations

Stations with bikes and scooters to spare can now send them straight to stations that have run out. Empty stations get first priority, and deliveries can leave without waiting for a full load.

Vans carry 16 bikes or scooters. Stations with more than 16 spaces can send trucks carrying up to 120 in a single trip.

### Follow a delivery

Look for the new blue City Bikes vans and trucks around town. The lettering on both matches your game language.

Open **City Bikes → Fleet status** and select **Follow a delivery vehicle** to watch a delivery from above. Select it again to switch to another van or truck.

### Choosing a station

The build menu now shows how many bikes and scooters each station can hold.

Thanks to **@toverux** on [Crowdin](https://crowdin.com/project/city-bikes) for improving the French translation.

## 1.0.0

Built for Cities: Skylines II 1.7.0f1.

- Place six bicycle storage buildings and hubs. Residents can borrow a City Bike or City Scoot and keep it through intermediate stops.
- When a route fails or ends without a parking space, City Bikes looks for legal parking after the rider gets off. Parking checks survive a save and reload. The service can also recover a bike if the game removes its rider mid-trip.
- Station signs follow the game's interface language in all 12 supported languages. Storage sheds have wall signs. Hubs have freestanding signs that check for paths, racks and hedges before appearing.
- Use the dashboard, settings, station and vehicle inspectors, and budget rows in the game's interface language. The 11 translations from English are AI-generated and await human review on Crowdin.
- Set a citywide rental fare, including free rides. Track hourly trips and income, station and fleet costs, and the estimated break-even fare.
- Find empty stations in the City Bikes panel. Select a station in the list to visit it.
- Empty stations get priority for refills. Vans can serve pedestrian streets from nearby connected local roads. Vans and trucks can split a delivery across several stations when space is limited.
- Replacement vehicles can retrieve a stranded load. Failed recoveries back off and pause after six attempts. A verified load with no safe pickup for 24 in-game hours leaves the fleet permanently. Full docks alone do not cause a loss.
- Existing saves keep rental, fleet and cargo records. The service clears abandoned loading and routing markers in batches while preserving active trips.
