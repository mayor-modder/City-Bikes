# City Bikes changelog

## 1.0.0

- Place six bicycle storage buildings and hubs. Residents can borrow a City Bike or City Scoot and keep it through intermediate stops.
- When a route fails or ends without a parking space, City Bikes looks for legal parking after the rider gets off. Parking checks survive a save and reload. The service can also recover a bike if the game removes its rider mid-trip.
- Station signs follow the game's interface language in all 12 supported languages. Storage sheds have wall posters. Hubs have freestanding signs that check for paths, racks and hedges before appearing.
- Use the dashboard, settings, station and vehicle inspectors, and budget rows in the game's interface language. The 11 translations from English are AI-generated and await human review on Crowdin.
- Set a citywide rental fare, including free rides. Track hourly trips and income, station and fleet costs, and the estimated break-even fare.
- Find empty stations in the City Bikes panel. Select a station in the list to visit it.
- Empty stations get priority for refills. Vans can serve pedestrian streets from nearby connected local roads. Vans and trucks can split a delivery across several stations when space is limited.
- Replacement vehicles can retrieve a stranded load. Failed recoveries back off and pause after six attempts. A verified load with no safe pickup for 24 in-game hours leaves the fleet permanently. Full docks alone do not cause a loss.
- Existing saves keep rental, fleet and cargo records. The service clears abandoned loading and routing markers in batches while preserving active trips.
