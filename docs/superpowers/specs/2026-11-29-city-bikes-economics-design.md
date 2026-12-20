# City Bikes economics

This is the original proposal. The [player guide](../../PLAYER_GUIDE.md) explains the current fare controls and budget.

The mayor sets one fare for the whole shared fleet. A rider's household pays the city once per rental. The city pays to build stations and maintain the fleet whether its bikes are busy or idle. Players can see how far fares go toward covering the service and can run it free.

## Player controls and defaults

Add a whole-unit fare in City Bikes settings using the existing **Apply to this city** workflow. Read the current value from the loaded save. Apply edits to future offers. Use the same fare for bikes and scooters, including pickups at public racks.

Proposed starting balance is 2 currency units per rental and 2 per fleet bike per simulation month. These are tuning choices. At one rental per bike per month the starting fare covers fleet maintenance. Station upkeep and actual usage change the operating break-even point. Allow zero and a practical high price for testing the ridership tradeoff. Show the units beside each setting or figure.

## Construction and maintenance

Use the native construction price on each of the six cloned station buildings. Inspect all six prices and their native upkeep before changing any prefab. If a variant has zero construction cost, assign a positive price on the clone proportional to its size, using comparable paid bicycle facilities for scale. Show and charge the same price through the native placement transaction. Existing stations accrue only future operating costs. Relocation, cancellation, refunds and unlimited-money play follow the game's building rules.

Accrue fleet maintenance in simulation time on each funded fleet unit, including stored, offered, rented, returned and in-transit units. The fleet ledger owns the count. Empty spaces, inbound reservations, native private bicycles and duplicate recovery records contribute zero. Count a transferred unit once across stations. Charge for elapsed service and carry fractional costs forward across saves. Paused time and time outside the game accrue zero. A station closure can leave outstanding fleet credits. Count surviving service assets until retirement and exclude abandoned ledger capacity that can no longer supply any bikes. Verify the removal lifecycle before choosing the authoritative count.

Use the native budget and treasury mechanisms where applicable. Keep inherited building upkeep in the native expense flow. Show attributable building upkeep and fleet maintenance separately in the program figures so each expense enters the total once. Let the normal city budget cover an operating deficit.

## Fare quote, choice and payment

Record the fare on the rental offer, including an offer for a previously returned bike. The household should weigh that one-time price when deciding whether to take the shared bike. Identify and verify the native decision point against the installed game before implementing billing. Preserve the rider's destination, trip purpose, available alternatives, and native travel costs. Apply only the shared offer's monetary cost. An independently assessed offer-acceptance decision using the game's monetary preferences can be considered if a bike-specific native cost cannot be expressed. Report the limitation and get agreement on any substitute before shipping it.

Use the first verified physical pickup as the payment event. The provider currently distinguishes an offer from the first observation of its borrower driving that particular bike. A free rental counts as a ride. A rejected or expired offer generates neither a ride nor a charge. Intermediate stops, group passengers, replans and getting back on the same bike incur no additional fare. A subsequent borrower gets a new quote.

Transfer the quoted amount from the renter's household to the city, with one settlement per lease. Follow native household affordability and treasury conventions. Validate the payer and the ability to settle before issuing a paid offer. If the household disappears or settlement becomes impossible at pickup, allow safe vehicle handling and record the pickup as unpaid with zero revenue. Never credit money the city did not receive. Treat the actual trip and settlement as distinct outcomes. Use a consistent update boundary for both sides of the transfer, recorded revenue and lease payment status so retry and reload cannot repeat a payment.

## What the mayor sees

In the same settings section, show the current fare, rides, fare revenue, fleet maintenance, attributable native station upkeep, and operating surplus or subsidy for a clearly labeled simulation month. Distinguish an open month from the last complete month. Use the last complete month with costs and pickups for the suggested fare. Divide recurring operating costs by its total first pickups, including free rides, and round up to the next whole fare unit. Show the period used. If the most recent complete month had zero pickups, explain that no fare could cover that month's costs at that ridership. During startup show that the estimate needs a full month. The estimate is informational. The mayor chooses whether to apply a new price.

Example: 600 in operating expenses and 300 pickups suggest a fare of 2. Free service with the same usage shows 600 in subsidy. At a fare of 3, 300 paying rentals would yield 300 in surplus. The higher fare may change how many riders accept it. Construction is a one-time investment and is excluded from operating break-even.

## Existing saves and verification

Extend the existing versioned save format. Persist the city fare, outstanding quotes and settlements, maintenance accrual and last accounted simulation time, and the periods used for the summary. Continue to read every older supported schema. Start operating expense accrual at migration time. Grandfather offers and rentals already underway at zero. Start reporting only pickups newly observed after migration. Never rebill construction or reconstruct financial transactions from diagnostic logs.

Verify with synthetic cases for free, paid, declined and reused rentals, changing the fare while an offer is open, joining a trip as a passenger, station removal, transfers, pausing, month rollover and save/reload on both sides of pickup. In a separately named playtest city, compare matched choices at zero and high fares, observe the quoted money cost or offer decision, and reconcile a confirmed pickup and a maintenance interval to actual monetary changes. Confirm construction preview and actual placement charge agree. Regression checks alone establish neither live treasury behavior nor demand response.

## Approaches considered

One citywide fare fits station and public-rack pickups and the mod's existing per-city settings workflow. This is the selected approach. Station overrides could support a free transit hub, but would require explicit pricing rules for public-rack pickups and transfers. Automatically updating prices to recover costs would also change the mayor's chosen subsidy as ridership fluctuates. The selected approach presents the estimate and leaves fare changes to the mayor.

Native economy integration details, the exact practical fare ceiling, station price balancing for any zero-cost variants and the maintenance posting cadence are implementation choices. Keep depot dispatch, fleet ownership and private-bike pricing independent of the new economics.
