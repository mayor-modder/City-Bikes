# How the fleet works

Each shared bike or scooter has one fleet credit. A credit represents a vehicle the city already owns. A station, rental or delivery can hold it, but two places cannot spend it at once. If ownership is unclear, the service holds the credit until it can verify the transfer.

For player controls, see the [player guide](../docs/PLAYER_GUIDE.md). For runtime checks, see [Testing City Bikes](PLAYTEST.md).

## Stations and reservations

A new station starts with one shared vehicle per indoor bicycle space. Outdoor racks remain public and do not increase the fleet. A station can accept a delivery only when both its fleet account and physical garage have room. Subtract stored stock, parked bikes and other inbound reservations before promising space.

A station offer reserves its dock until pickup or cancellation. A returned bike offered at a public rack leaves its original dock free. A parking repair can temporarily hold stored stock to make room for a returning bike. Held stock cannot be loaded or rented. The journal pairs `parking_stock_held` and `parking_stock_released` by asset, loan and station account.

## Rental and return

1. The game chooses the route. A nearby offer includes a fare quote. Only a verified pickup counts as a rental. Keep the same bike and fare through intermediate stops.
2. On the walk home, the service protects the parked bike from premature deletion. A normal return requires a completed journey, matching ownership, an empty vehicle and legal parking. A temporary owner holds the finished rental for reuse or collection.
3. If a route ends without parking, check that the rider dismounted and the vehicle is empty before trying a nearby rack, then an eligible station garage. Never move the rider. A missing rider also requires ownership and parking checks.
4. A finished rental at a rack can be borrowed there. An indoor return reserves space at its physical station. Confirm removal of the parked entity before converting its credit to stored stock.

A parking request alone proves nothing about completion. `rental_reparked` confirms parking. Look for `rental_returned` or `orphan_returned` to confirm a completed return.

### When the rack has no road access

An idle, completed rental at walkable parking with no usable local stop within 200 m can return to its supplying station. Reserve a dock there and hold the credit before requesting removal. Release that credit only after confirming the vehicle is gone. If the station is full or gone, leave the bike available at the rack.

If the game removes a vehicle outside a transfer, reconcile its existing credit. A canceled station offer keeps its reserved dock. Otherwise favor isolated stations below target, then the supplying station, then another station with room. Never dispatch a van to a missing vehicle without a verified pickup location.

## Dispatch

Defaults for new cities come from `DistributionSettings.cs` and `DistributionPolicy.cs`. Every city uses 16-space vans and 120-space trucks. Existing loads stay aboard.

| Rule | Default |
| --- | --- |
| Overnight collection | 01:00–05:00, balancing toward 80% stock |
| Daytime relief | Below 20% stock, or 30% at underground hubs, replenishing toward 60% |
| Vans | 16 vehicles, 8 stops, 8 vans citywide, 1 per dispatching station |
| Trucks | Up to 120 vehicles and 32 stops from stations with more than 16 spaces and suitable access |
| Local driving distance | 750 m each way from the collection area’s reference point |
| Whole trip | 2,500 m including the return to the depot |
| Fallback delivery | Up to 1,500 m |

Empty stations with room and no inbound delivery take priority over new recovery trips. Serve the longest wait first, favoring larger stations in a tie. A brief return preserves the previous wait until 5% of the docks or eight vehicles are available, whichever comes first. Only empty stations qualify for urgent trips. After one retry, move to the next page of empty stations or refresh the list. Unfinished route searches keep their progress. One confirmed reservation is enough for an urgent dispatch. Loaded vehicles continue their trips. Empty stations request all free docks up to the truck limit. Compare the three nearest collection routes with direct deliveries. Check the largest load and the nearest other donor, then rotate through one additional donor at a time. Donors normally keep their target inventory. After about 22 game minutes, a daytime direct delivery may draw on half the stock between the donor’s target and its own shortage threshold. With a 60% target and a 20% threshold, the sender keeps at least 40%. Overnight targets still apply.

Two kinds of trips can go up to 12 km when the regular limit is shorter. A station below its daytime shortage threshold with no delivery on the way can request a truck carrying at least 17 vehicles. An empty station that has waited about 22 game minutes can receive a direct transfer of at least eight. At most half the delivery fleet can take these longer trips, with a minimum of one. Daytime refills at underground hubs are capped at 60 vehicles until the hub runs out.

Vans can leave with eight confirmed pickups, or four after five eligible game minutes. Trucks can serve empty stations immediately when confirmed reservations exceed van capacity. Send a van if the truck route is still pending and a van route is ready. Transfer reserved stock at each donor station in one batch.

`CollectionRoundDispatch.cs` groups nearby pickups by loading point. `CollectionRoutePlanner.cs` and `CollectionRouteCosts.cs` compare directed driving distances. A failed pickup releases that stop’s claims. Reuse planned distances only while the collection point still matches its lane, position and curve. Only off-street stops can wait for extra pickups.

## Loading and delivery

`DistributionVanSystem.cs` handles movement. `DistributionService.cs` owns the manifest. Confirm the vehicle, lane, endpoint, capacity and ownership again at arrival.

- Depots need direct road access. Pedestrian streets can receive deliveries via a connected walk of up to 200 m to a local curb. Check the actual road connection and elevation. A nearby freeway does not qualify.
- Reserve loading lanes to prevent conflicts. Vans and trucks prefer off-street loading but can use a local street for up to three game minutes, including up to two minutes to confirm pickup.
- Load station stock only after arrival. At a rack, request removal for the bikes within reach together. Confirm each removal while the collector is still there before adding that bike to the manifest.
- Recheck the next pickup before leaving a verified stop. If its lane is busy or inaccessible, release the uncollected reservations and deliver the current load.
- If a loaded vehicle loses its route, let it try another station. Other collectors can still serve the original destination. Leave time to depart a street stop even when route estimates are pending.
- Reserve only the batch that fits. Each delivered vehicle consumes one inbound slot. Route remaining cargo to another station or return loaded to the depot. A full or deleted destination never creates a refund.

## Lost vehicles and stranded loads

A van or truck stuck in traffic for 30 game minutes frees its dispatch slot. Check that it belongs to City Bikes, is stationary and has moved less than two metres. A new route or a reload does not reset the timer. Street loading still has its own three-minute limit.

Keep cargo at the last verified position if a collector disappears. A replacement must reach a safe stop there before taking custody. A van can recover a truck’s remaining cargo if it fits.

Failed recovery trips wait 4,096 simulation frames before retrying. The delay doubles after each failure. Six consecutive failures suspend retries until access returns or the player selects **Apply to this city**.

A separate timer runs only while detached cargo has a verified position and no safe pickup. Full docks, busy lanes, pending routes and unavailable vans do not count. Restoring access resets the timer. After 24 consecutive in-game hours, retire only credits that still belong exclusively to this load and whose vehicles are absent. Keep ambiguous credits on hold.

## Saves

`CityBikesPersistence.cs` and `DistributionSave.cs` remap entities and preserve accounts, rentals, holds, cargo, reservations, recovery counters and settings. Reconcile ownership before cleaning up abandoned route markers. Preserve active targets and outstanding path requests.

A station from a development save without fleet records starts with no new allocation. A verified delivery can restock it. **Initialize empty legacy stations** explicitly funds eligible stations and leaves unmarked bikes untouched. Never run this as an automatic migration.
