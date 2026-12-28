from pathlib import Path
import re
import unittest


SOURCE = Path(__file__).resolve().parents[1] / "CityBikes"


def source(name):
    return (SOURCE / f"{name}.cs").read_text(encoding="utf-8-sig")


def method(file, signature):
    text = source(file)
    start = text.index(signature)
    return text[start:text.index("\n    }", start)]


class BikeshareEconomicsLifecycleTests(unittest.TestCase):
    def test_older_saves_keep_their_existing_layout_and_grandfather_offers(self):
        read = method("CityBikesPersistence", "public void Deserialize<TReader>")
        write = method("CityBikesPersistence", "public void Serialize<TWriter>")
        lease = source("ProviderLease")

        self.assertRegex(read, r"if \(schema < 1 \|\| schema > 10\)")
        self.assertIn("writer.Write(10);", write)
        self.assertIn("station.Rentals.Snapshot", write)
        self.assertRegex(read, r"if \(schema >= 10\)\s*\{\s*reader\.Read\(out int hours\);")
        self.assertRegex(lease, r"public int FareQuote;")
        self.assertRegex(lease, r"public Entity FareHousehold;")
        self.assertRegex(lease, r"public int FarePayment = -1;")
        self.assertRegex(
            read,
            r"if \(schema >= 8\)\s*\{[^{}]+\}\s*else if \(lease\.Rented\) lease\.FarePayment = 0;",
        )

        fare_fields = ["FareQuote", "FareHousehold", "FarePayment"]
        self.assertEqual(re.findall(r"reader\.Read\(out lease\.(Fare\w+)\)", read), fare_fields)
        self.assertEqual(re.findall(r"writer\.Write\(lease\.(Fare\w+)\)", write), fare_fields)
        self.assertRegex(read, r"DeserializeDistribution\(reader, schema\);\s*if \(schema >= 8\) DeserializeEconomy\(reader\);\s*if \(schema >= 9\) DeserializeRentalHistory\(reader\);\s*else ResetRentalHistory\(\);")
        self.assertRegex(write, r"SerializeDistribution\(writer\);\s*SerializeEconomy\(writer\);\s*SerializeRentalHistory\(writer\);")

    def test_only_the_paired_native_driver_can_trigger_one_settlement(self):
        observer = method("BikeProviderSystem", "private void ObserveProviderLease(")
        driving = method("BikeshareProbeSystem", "private bool Driving(")
        economy = method("CityBikesEconomics", "private void SettleRentalFare(")
        callers = [file.stem for file in SOURCE.glob("*.cs")
                   if re.search(r"\bSettleRentalFare\(lease\)", source(file.stem))]

        self.assertEqual(callers, ["BikeProviderSystem"])
        self.assertEqual(observer.count("SettleRentalFare(lease)"), 1)
        self.assertIn("var driving = Driving(actor, lease.Bike);", observer)
        self.assertIn("m_Vehicle == bicycle", driving)
        self.assertIn("CreatureVehicleFlags.Driver", driving)
        self.assertIn("!EntityManager.HasComponent<ParkedCar>(bicycle)", driving)
        self.assertRegex(
            observer,
            r"if \(driving && !lease\.Rented\)\s*\{[^{}]*lease\.Rented = true;[^{}]*SettleRentalFare\(lease\);",
        )
        self.assertRegex(economy, r"if \(lease\.FarePayment >= 0\) return;\s*var fare = lease\.FareQuote;")
        self.assertRegex(economy, r"lease\.FarePayment = received;\s*[^;{}]*_economy\.RecordPickup\(received\);")

    def test_reusing_a_returned_bike_quotes_the_next_renter_before_replanning(self):
        issue = method("BikeProviderSystem", "private bool TryProviderOffer(")
        reuse = method("ReturnedBikeService", "private bool OfferReturned(")

        self.assertRegex(issue, r"OfferReturned\(returned,.*\bfare, household\)")
        self.assertRegex(
            reuse,
            r"lease\.FareQuote = fare;\s*lease\.FareHousehold = fare > 0 \? payer : Entity\.Null;"
            r"\s*lease\.FarePayment = -1;",
        )
        self.assertLess(reuse.index("lease.FarePayment = -1;"), reuse.index("RegisterProviderLease(lease);"))
        self.assertLess(reuse.index("RegisterProviderLease(lease);"), reuse.index("PathFlags.Obsolete"))

    def test_only_the_city_bikes_panel_controls_fare_changes(self):
        settings = source("CityBikesSettings")
        bridge = source("CityBikesPanelUISystem")
        self.assertNotIn("PendingFare", settings)
        self.assertNotIn("ProgramBudget", settings)
        self.assertIn('TriggerBinding<int>(Group, "setFare", SetFare)', bridge)
        update = method("CityBikesPanelUISystem", "private void SetFare(")
        self.assertRegex(update, r"\bInGame\b")
        self.assertIn("fare < 0 || fare > BikeshareEconomy.MaxFare", update)
        self.assertIn("_service.SetRentalFare(fare)", update)
