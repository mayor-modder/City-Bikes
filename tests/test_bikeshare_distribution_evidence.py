import importlib.util
import json
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

from CityBikes.journal_segments import read_capture

MODULE = Path(__file__).resolve().parents[1] / "CityBikes/verify_distribution.py"
spec = importlib.util.spec_from_file_location("distribution_verifier", MODULE)
verifier = importlib.util.module_from_spec(spec)
spec.loader.exec_module(verifier)

def row(name, **values):
    result = dict(session="session", eventName=name, tour="tour", asset="asset", loan="loan",
                  van="1:1", target="3:1", endpoint="4:1", source="source", destination="destination", frame=10,
                  fleet=4,stored=3,offered=0,rented=0,idle=0,held=0,cargo=1,cleanup=0,
                  distance=100.0,endpointDistance=1.0,pathEnd=True,bikeExists=False,
                  sourceFleet=3,sourceStored=2,destinationFleet=1,destinationStored=1,
                  stationStock=False,vanX=0,vanY=0,vanZ=0,recoveryX=0,recoveryY=0,recoveryZ=0,pickupDistance=0)
    result.update(values)
    return result

def delivered_trace():
    return [
        row("loading_started",bikeExists=True,held=1,cargo=0),
        row("bike_loaded"),
        row("delivery_ready"),
        row("bike_delivered",sourceFleet=2,destinationFleet=2,destinationStored=2,stored=4,cargo=0),
        row("tour_completed",asset="",stored=4,cargo=0),
    ]

class CargoResolutionTests(unittest.TestCase):
    def manifest(self, detached, units):
        return dict(eventName="capture_started", session="session",
                    inheritedTours=[dict(tour="tour", van="0:0" if detached else "1:1", cargoDetached=detached)],
                    inheritedCargo=[dict(asset=f"a{i}", loan=f"l{i}", source="source",
                                         stationStock=False, tour="tour") for i in range(units)])

    def retirement(self):
        before = row("cargo_retirement_ready", asset="a0", loan="l0", destination="", tourCargo=1,
                     deliveryUnits=0, van="0:0", blockedFrames=262144, frame=310000)
        after = dict(before, eventName="cargo_retired", fleet=3, cargo=0, tourCargo=0, sourceFleet=2)
        return [self.manifest(True, 1), before, after]

    def test_retirement_never_restores_stock(self):
        trace = self.retirement()
        result = verifier.verify(trace, required_completed=0)
        self.assertTrue(result["passed"], result["errors"])
        self.assertEqual((1, 0, 0), (result["retiredCargo"], result["pendingCargo"], result["delivered"]))
        for changes in (dict(blockedFrames=262143), dict(loan="other"), dict(van="1:1"),
                        dict(destination="station"), dict(bikeExists=True), dict(deliveryUnits=1)):
            with self.subTest(changes=changes):
                trace = self.retirement()
                for entry in trace[1:]:
                    entry.update(changes)
                self.assertFalse(verifier.verify(trace, required_completed=0)["passed"])
        trace = self.retirement()
        for invalid in (trace[:1]+trace[2:], trace+trace[1:], [self.manifest(False, 1), *trace[1:]],
                        [*trace[:2], dict(trace[2], stored=4, fleet=4, sourceStored=3, sourceFleet=3)]):
            self.assertFalse(verifier.verify(invalid, required_completed=0)["passed"])

    def split_load(self):
        trace = [self.manifest(False, 2)]
        for i in range(2):
            before = row("delivery_ready", asset=f"a{i}", loan=f"l{i}", localRound=True, target=f"{3+i}:1",
                         frame=10+i, destination=f"receiver{i}", fleet=6, sourceFleet=4-i,
                         stored=4+i, cargo=2-i, receivingSlots=1, deliveryUnits=1, tourCargo=2-i)
            after = dict(before, eventName="bike_delivered", stored=5+i, cargo=1-i, tourCargo=1-i,
                         deliveryUnits=0, destinationStored=2, destinationFleet=2, sourceFleet=3-i)
            trace.extend([before, after])
            if not i:
                trace.append(dict(after, eventName="delivery_remainder", asset="", loan=""))
        return trace

    def test_partial_drops_require_verified_stops_and_conserved_remainder(self):
        trace = self.split_load()
        result = verifier.verify(trace, required_completed=0)
        self.assertTrue(result["passed"], result["errors"])
        self.assertEqual((1, 2, 0), (result["splitDeliveries"], result["delivered"], result["pendingCargo"]))
        self.assertFalse(verifier.verify(trace[:3]+trace[4:], required_completed=0)["passed"])
        for i, changes in ((1, dict(deliveryUnits=2)), (2, dict(deliveryUnits=1)), (3, dict(tourCargo=0)),
                           (4, dict(pathEnd=False)), (5, dict(van="4:1"))):
            with self.subTest(changes=changes):
                trace = self.split_load()
                trace[i].update(changes)
                self.assertFalse(verifier.verify(trace, required_completed=0)["passed"])


class PathOnlyReturnEvidenceTests(unittest.TestCase):
    def trace(self):
        before=row("path_return_ready",van="0:0",tour="",assetState=6,source="home",destination="home",sourceFleet=4,destinationFleet=4,sourceStored=3,destinationStored=3,stored=3,held=1,cargo=0,inbound=1)
        after=dict(before,eventName="path_return_completed",stored=4,held=0,inbound=0,sourceStored=4,destinationStored=4)
        return [before,after]

    def test_observed_removal_restores_one_credit_to_same_home(self):
        result=verifier.verify(self.trace(),required_completed=0)
        self.assertTrue(result["passed"],result["errors"])

    def test_visible_bike_cannot_restore_available_stock(self):
        trace=self.trace();trace[0]["bikeExists"]=True
        self.assertFalse(verifier.verify(trace,required_completed=0)["passed"])

    def test_automatic_return_cannot_change_home(self):
        trace=self.trace()
        for entry in trace:entry["destination"]="another-station"
        self.assertFalse(verifier.verify(trace,required_completed=0)["passed"])

    def test_duplicate_completion_is_rejected(self):
        trace=self.trace();trace.append(dict(trace[-1]))
        self.assertFalse(verifier.verify(trace,required_completed=0)["passed"])

    def test_inventory_partition_alone_does_not_prove_credit_return(self):
        trace=self.trace();trace[-1].update(stored=3,held=1,inbound=1,sourceStored=3,destinationStored=3)
        self.assertFalse(verifier.verify(trace,required_completed=0)["passed"])

    def test_cargo_cannot_use_the_automatic_return_exception(self):
        trace=self.trace();trace[0].update(held=0,cargo=1)
        self.assertFalse(verifier.verify(trace,required_completed=0)["passed"])

class DistributionEvidenceTests(unittest.TestCase):
    def test_loading_rejects_highway_or_unproved_walk_access(self):
        for override in ({"loadingAccessValid":False},{"loadingHighway":True},{"loadingWalk":201},{"loadingRoad":"0:0"}):
            trace=delivered_trace()
            trace[0].update(loadingAccessChecked=True,loadingAccessValid=True,loadingHighway=False,loadingWalk=50,loadingRoad="9:1",loadingLane="10:1")
            trace[0].update(override)
            self.assertFalse(verifier.verify(trace)["passed"])

    def test_connected_local_walk_loading_passes(self):
        trace=delivered_trace()
        trace[0].update(loadingAccessChecked=True,loadingAccessValid=True,loadingHighway=False,loadingWalk=120,loadingRoad="9:1",loadingLane="10:1")
        self.assertTrue(verifier.verify(trace)["passed"])

    def test_station_handoff_requires_connected_stop_and_physical_arrival(self):
        for mode, walk, gap, accepted in (
                ("walk", 200, 3, True), ("direct", 12, 1, True), ("walk", 200.1, 2, False),
                ("none", 1, 1, False), ("walk", 20, 3.1, False), ("walk", float("nan"), 2, False),
                ("walk", None, 1, False), ("walk", True, 0, False)):
            with self.subTest(mode=mode, walk=walk, gap=gap):
                rows = delivered_trace()
                rows[3].update(stationAccess=mode, stationWalk=walk, endpointDistance=gap)
                self.assertEqual(verifier.verify(rows)["passed"], accepted)

    def test_observed_native_loading_and_atomic_delivery_pass(self):
        result=verifier.verify(delivered_trace())
        self.assertTrue(result["passed"],result["errors"])
        self.assertEqual(result["delivered"],1)

    def test_native_loss_requires_earlier_marker_and_actual_arrival(self):
        rows=delivered_trace()[1:]
        rows[0].update(nativeRecovery=True,target="marker",recoveryMarker="marker")
        self.assertFalse(verifier.verify(rows)["passed"])
        rows.insert(0,row("bike_stranded",tour="",van="0:0",nativeRecovery=True,recoveryMarker="marker",assetState=6,held=1,cargo=0))
        self.assertTrue(verifier.verify(rows)["passed"])
        rows[1]["target"]="different marker"
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_matching_recovery_identity_cannot_bypass_proximity(self):
        rows=delivered_trace()[1:]
        rows[0].update(nativeRecovery=True,target="marker",pickupTarget="marker",vanX=100,pickupDistance=100)
        rows.insert(0,row("bike_stranded",tour="",van="0:0",nativeRecovery=True,recoveryMarker="marker",assetState=6,held=1,cargo=0))
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_matching_recovery_identity_requires_recorded_geometry(self):
        rows=delivered_trace()[1:]
        rows[0].update(nativeRecovery=True,target="marker")
        del rows[0]['vanX']
        rows.insert(0,row("bike_stranded",tour="",van="0:0",nativeRecovery=True,recoveryMarker="marker",assetState=6,held=1,cargo=0))
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_direct_recovery_distance_must_match_recorded_position(self):
        rows=delivered_trace()[1:]
        rows[0].update(nativeRecovery=True,target="marker",vanX=12,pickupDistance=1)
        rows.insert(0,row("bike_stranded",tour="",van="0:0",nativeRecovery=True,recoveryMarker="marker",assetState=6,held=1,cargo=0))
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_native_loss_does_not_authorize_teleport_loading(self):
        rows=delivered_trace()[1:]
        rows[0].update(nativeRecovery=True,target="marker",recoveryMarker="marker",pathEnd=False)
        rows.insert(0,row("bike_stranded",tour="",van="0:0",nativeRecovery=True,recoveryMarker="marker",assetState=6,held=1,cargo=0))
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_clustered_native_recovery_requires_recorded_geometry(self):
        rows=delivered_trace()[1:]
        rows[0].update(nativeRecovery=True,target="previous nearby marker",recoveryMarker="marker",pickupTarget="marker",vanX=12,vanY=0,vanZ=0,pickupDistance=12)
        rows.insert(0,row("bike_stranded",tour="",van="0:0",nativeRecovery=True,recoveryMarker="marker",assetState=6,held=1,cargo=0,recoveryX=0,recoveryY=0,recoveryZ=0))
        self.assertTrue(verifier.verify(rows)["passed"])
        rows[1]["vanX"]=100
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_all_deliveries_need_some_nontrivial_native_travel(self):
        rows=delivered_trace()
        for r in rows:r["distance"]=0
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_restored_recovery_requires_saved_marker_custody(self):
        rows=delivered_trace()[1:]
        rows[0].update(nativeRecovery=True,target="remapped marker",recoveryMarker="remapped marker")
        snapshot=dict(session="session",assets=[dict(asset="asset",loan="loan",nativeRecovery=True,state=6,inventoryState=4,recoveryKnown=True,recoveryMarker=True,custodian="remapped marker",exists=False,recoveryX=0,recoveryY=0,recoveryZ=0)])
        self.assertTrue(verifier.verify(rows,restored=snapshot)["passed"])
        snapshot['assets'][0]['inventoryState']=5
        self.assertFalse(verifier.verify(rows,restored=snapshot)["passed"])

    def test_unfinished_tour_cannot_supply_completed_travel_evidence(self):
        rows=delivered_trace()
        for r in rows:r['distance']=0
        rows += [row('loading_started',asset='pending',tour='unfinished',bikeExists=True,held=1,cargo=0),row('bike_loaded',asset='pending',tour='unfinished'),row('delivery_ready',asset='pending',tour='unfinished',distance=100)]
        self.assertFalse(verifier.verify(rows)['passed'])

    def test_completed_tour_cannot_leave_loaded_cargo_undelivered(self):
        rows=delivered_trace()[:3]+[row('tour_completed',asset='')]
        self.assertFalse(verifier.verify(rows)['passed'])

    def test_later_delivery_cannot_validate_an_early_tour_completion(self):
        trace = delivered_trace()
        trace.insert(2, trace.pop())
        result = verifier.verify(trace)
        self.assertFalse(result["passed"])
        self.assertTrue(any("undelivered cargo" in error for error in result["errors"]))

    def test_completed_empty_tour_cannot_accept_later_cargo(self):
        trace = delivered_trace()
        trace.insert(0, trace.pop())
        result = verifier.verify(trace)
        self.assertFalse(result["passed"])
        self.assertTrue(any("after tour completion" in error for error in result["errors"]))

    def test_completed_tour_cannot_leave_bike_removal_unresolved(self):
        trace = delivered_trace()
        trace.insert(-1, row("loading_started", asset="pending", loan="pending-loan",
                             bikeExists=True, held=1, cargo=0))
        result = verifier.verify(trace)
        self.assertFalse(result["passed"])
        self.assertTrue(any("pending bicycle removal" in error for error in result["errors"]))

    def test_completion_also_requires_resolving_pending_removals_from_capture_start(self):
        marker = dict(session="session", eventName="capture_started",
                      inheritedTours=[dict(tour="older", van="1:1")],
                      pendingLoads=[dict(tour="older", asset="old-asset", loan="old-loan",
                                         source="source", van="1:1", stationStock=False)])
        trace = [marker, row("tour_completed", tour="older", asset="", stored=4, cargo=0),
                 row("tour_dispatched", asset="", stored=4, cargo=0), *delivered_trace()]
        self.assertFalse(verifier.verify(trace)["passed"])

    def test_unfinished_manifest_cannot_prove_bulk_delivery(self):
        rows=delivered_trace()+[row('bike_loaded',asset='pending1',tour='unfinished',stationStock=True),row('bike_loaded',asset='pending2',tour='unfinished',stationStock=True,stored=2,cargo=2)]
        self.assertFalse(verifier.verify(rows,minimum_bulk=2)['passed'])

    def test_other_tour_cannot_confirm_a_loading_intent(self):
        rows=delivered_trace()
        rows[0]['tour']='actual collector'
        self.assertFalse(verifier.verify(rows)['passed'])

    def test_deferred_removal_can_confirm_an_earlier_physical_load(self):
        rows=delivered_trace()
        rows[1].update(pathEnd=False,endpointDistance=-1)
        self.assertTrue(verifier.verify(rows)['passed'])
        rows[0]['pathEnd']=False
        self.assertFalse(verifier.verify(rows)['passed'])

    def test_deferred_removal_cannot_switch_collecting_van(self):
        rows=delivered_trace()
        rows[1].update(pathEnd=False,endpointDistance=-1,van='different van')
        self.assertFalse(verifier.verify(rows)['passed'])

    def test_duplicate_delivery_is_rejected(self):
        rows=delivered_trace()
        rows.append(rows[3].copy())
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_different_assets_cannot_load_the_same_loan(self):
        trace = [row("bike_loaded", asset=asset, stationStock=True, stored=2, cargo=2)
                 for asset in ("one", "two")]
        for asset, stored, cargo in (("one", 2, 2), ("two", 3, 1)):
            trace.append(row("delivery_ready", asset=asset, stationStock=True, stored=stored, cargo=cargo))
            trace.append(row("bike_delivered", asset=asset, stationStock=True, sourceFleet=2,
                             destinationFleet=2, destinationStored=2, stored=stored+1, cargo=cargo-1))
        trace.append(row("tour_completed", asset="", stored=4, cargo=0))
        result = verifier.verify(trace, minimum_bulk=2)
        self.assertFalse(result["passed"])
        self.assertTrue(any("loan loaded more than once" in error for error in result["errors"]))

    def test_unidentified_or_invented_completion_cannot_meet_tour_threshold(self):
        for tour in ("", "no-observed-delivery"):
            with self.subTest(tour=tour):
                trace = delivered_trace()
                trace.append(row("tour_completed", tour=tour, asset="", stored=4, cargo=0))
                self.assertFalse(verifier.verify(trace, required_completed=2)["passed"])

    def test_tour_completion_requires_its_van_to_reach_the_depot(self):
        for change in ({"van": "0:0"}, {"van": "2:1"}, {"target": ""},
                       {"pathEnd": False}, {"endpointDistance": 31}, {"endpoint": "0:0"}):
            with self.subTest(change=change):
                trace = delivered_trace()
                trace[-1].update(change)
                self.assertFalse(verifier.verify(trace)["passed"])

    def test_native_bike_must_disappear_before_cargo(self):
        rows=delivered_trace()
        rows[1]["bikeExists"]=True
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_delivery_requires_physical_arrival(self):
        rows=delivered_trace()
        rows[2]["pathEnd"]=False
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_destination_credit_delta_is_checked(self):
        rows=delivered_trace()
        rows[3]["destinationStored"]=3
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_network_credit_cannot_be_minted(self):
        rows=delivered_trace()
        rows[3]["fleet"]=5
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_wrong_van_cannot_deliver_manifest(self):
        rows=delivered_trace()
        rows[3]["van"]="2:1"
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_failed_route_keeps_cargo_unavailable(self):
        rows=delivered_trace()[:2]+[row("route_failed")]
        result=verifier.verify(rows,required_completed=0)
        self.assertTrue(result["passed"],result["errors"])
        self.assertEqual(result["pendingCargo"],1)
        self.assertEqual(result["delivered"],0)

    def test_capture_with_a_recovered_write_gap_cannot_pass(self):
        trace = delivered_trace()
        trace.append(dict(session="session", eventName="journal_interrupted"))
        result = verifier.verify(trace)
        self.assertFalse(result["passed"])
        self.assertTrue(any("gap" in error for error in result["errors"]))

    def test_resumed_empty_capture_cannot_use_the_previous_session_deliveries(self):
        with TemporaryDirectory() as root:
            journal = Path(root) / "distribution-events.jsonl"
            previous = [dict(session="session", eventName="capture_started"),
                        row("tour_dispatched", asset="", stored=4, cargo=0), *delivered_trace()]
            restarted = dict(session="resumed", eventName="capture_started")
            journal.write_text("\n".join(map(json.dumps, [*previous, restarted])), encoding="utf-8")
            _, selected = read_capture(journal, "session", "resumed")
            self.assertFalse(verifier.verify(selected)["passed"])
            _, selected = read_capture(journal, "session", "session")
            self.assertTrue(verifier.verify(selected)["passed"])

    def test_restore_checks_starting_manifests_even_if_no_cargo_moves(self):
        marker = dict(session="session", eventName="capture_started", captureSchema=1,
                      inheritedTours=[dict(tour="existing", van="0:0", cargoDetached=True)],
                      inheritedCargo=[dict(tour="existing", asset="held", loan="saved-loan",
                                           source="source", stationStock=False)])
        restored = row("service_restored", captureSchema=1, tours=1, cargo=1)
        result = verifier.verify([marker, restored], required_completed=0)
        self.assertTrue(result["passed"], result["errors"])
        self.assertEqual((result["inheritedTours"], result["inheritedCargo"]), (1, 1))
        for field in ("inheritedTours", "inheritedCargo"):
            incomplete = dict(marker)
            del incomplete[field]
            if field == "inheritedTours":
                del incomplete["inheritedCargo"]
            with self.subTest(missing=field):
                result = verifier.verify([incomplete, restored], required_completed=0)
                self.assertFalse(result["passed"])
                self.assertTrue(any("restored" in error for error in result["errors"]))

    def test_restore_with_empty_manifest_and_no_cargo_is_valid(self):
        marker = dict(session="session", eventName="capture_started", captureSchema=1,
                      inheritedTours=[], inheritedCargo=[])
        restored = row("service_restored", captureSchema=1, tours=0, stored=4, cargo=0)
        result = verifier.verify([marker, restored], required_completed=0)
        self.assertTrue(result["passed"], result["errors"])

    def test_inherited_cargo_can_be_delivered_but_does_not_prove_a_fresh_tour(self):
        start = dict(session="session", eventName="capture_started",
                     inheritedTours=[dict(tour="in-flight", van="1:1")],
                     inheritedCargo=[dict(tour="in-flight", asset="existing", loan="existing-loan",
                                          source="source", stationStock=False)])
        earlier_cargo = [dict(event, tour="in-flight", asset="existing", loan="existing-loan")
                         for event in delivered_trace()[2:]]
        fresh = [row("tour_dispatched", asset="", stored=4, cargo=0), *delivered_trace()]
        proof = verifier.verify([start, *earlier_cargo, *fresh])
        self.assertTrue(proof["passed"], proof["errors"])
        self.assertEqual((1, 1, 2), (proof["completedTours"], proof["loaded"], proof["delivered"]))
        self.assertFalse(verifier.verify([start, *earlier_cargo])["passed"])
        earlier_cargo[1]["loan"] = "different"
        self.assertFalse(verifier.verify([start, *earlier_cargo, *fresh])["passed"])

    def test_inherited_loading_needs_the_exact_pending_removal(self):
        marker = dict(session="session", eventName="capture_started",
                      inheritedTours=[dict(tour="tour", van="1:1")])
        pending = dict(tour="tour", asset="asset", van="1:1", loan="loan",
                       source="source", stationStock=False)
        trace = delivered_trace()[1:]
        self.assertFalse(verifier.verify([marker, *trace], required_completed=0)["passed"])
        result = verifier.verify([dict(marker, pendingLoads=[pending]), *trace], required_completed=0)
        self.assertTrue(result["passed"], result["errors"])

    def test_replacement_handoff_needs_both_lane_and_arrival_proof(self):
        marker = dict(session="session", eventName="capture_started",
                      inheritedTours=[dict(tour="tour", van="2:1", recoveryTarget="rendezvous")],
                      inheritedCargo=[dict(tour="tour", asset="asset", loan="loan", source="source",
                                           stationStock=False)])
        tail = [dict(event, van="2:1") for event in delivered_trace()[2:]]
        for change, ok in [
            ({}, True), (dict(cargoWalk=0, cargoAccess="direct", heavy=True), True),
            (dict(cargoWalk=32, cargoOffset=3, endpointDistance=3), True),
            (dict(cargoLane="0:0"), False), (dict(cargoAccess="none"), False),
            (dict(cargoOffset=3.1), False), (dict(cargoWalk=33), False),
            (dict(cargoWalk=float("nan")), False), (dict(cargoWalk=0), False),
            (dict(endpointDistance=3.01), False), (dict(heavy=True), True), (dict(heavy=None), False),
            (dict(cargoAccess="direct", cargoWalk=1), False), (dict(cargoOffset=None), False),
        ]:
            with self.subTest(change=change):
                proof = row("cargo_recovered", van="2:1", target="rendezvous", cargoLane="3:4",
                            cargoAccess="walk", cargoOffset=1, cargoWalk=12, heavy=False)
                proof.update(change)
                result = verifier.verify([marker, proof, *tail], required_completed=0)
                self.assertEqual(ok, result["passed"], result["errors"])

    def test_inherited_recovery_needs_the_exact_pending_rendezvous(self):
        marker = dict(session="session", eventName="capture_started",
                      inheritedTours=[dict(tour="tour", van="2:1", recoveryTarget="rendezvous")],
                      inheritedCargo=[dict(tour="tour", asset="asset", loan="loan",
                                           source="source", stationStock=False)])
        recovery = row("cargo_recovered", van="2:1", target="rendezvous")
        tail = [dict(event, van="2:1") for event in delivered_trace()[2:]]
        result = verifier.verify([marker, recovery, *tail], required_completed=0)
        self.assertTrue(result["passed"], result["errors"])
        recovery["target"] = "different"
        self.assertFalse(verifier.verify([marker, recovery, *tail], required_completed=0)["passed"])

    def test_new_capture_format_requires_dispatch_even_after_marker_expires(self):
        trace = [dict(event, captureSchema=1) for event in delivered_trace()]
        self.assertFalse(verifier.verify(trace)["passed"])
        dispatched = row("tour_dispatched", captureSchema=1, asset="", stored=4, cargo=0)
        self.assertTrue(verifier.verify([dispatched, *trace])["passed"])
        self.assertFalse(verifier.verify([*trace, dispatched])["passed"])

    def test_station_stock_needs_no_native_bike_deletion(self):
        rows=delivered_trace()[1:]
        for event in rows[:3]:
            event["stationStock"] = True
        result=verifier.verify(rows)
        self.assertTrue(result["passed"],result["errors"])

    def test_funding_must_be_explicit(self):
        rows=delivered_trace()
        rows.append(row("unexpected",fleet=5,stored=5,cargo=0))
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_replacement_cannot_deliver_before_cargo_rendezvous(self):
        rows=delivered_trace()
        rows.insert(2,row("recovery_dispatched",van="2:1"))
        for event in rows[3:]: event["van"]="2:1"
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_detached_cargo_cannot_be_delivered_until_it_is_recovered(self):
        for event in ("cargo_recovery_required", "cargo_parked_at_depot", "cargo_held_without_depot"):
            with self.subTest(event=event):
                trace = delivered_trace()
                trace.insert(2, row(event, asset=""))
                result = verifier.verify(trace)
                self.assertFalse(result["passed"])
                self.assertTrue(any("recovered stranded cargo" in error for error in result["errors"]))

    def test_staged_cargo_can_deliver_after_a_verified_rendezvous(self):
        trace = delivered_trace()
        trace[2:2] = [row("cargo_parked_at_depot", asset=""),
                      row("recovery_dispatched", van="2:1", target="rendezvous"),
                      row("cargo_recovered", van="2:1", target="rendezvous")]
        for event in trace[5:]:
            event["van"] = "2:1"
        result = verifier.verify(trace)
        self.assertTrue(result["passed"], result["errors"])

    def test_verified_recovery_authorizes_replacement_delivery(self):
        rows=delivered_trace()
        rows[2:2]=[row("recovery_dispatched",van="2:1"),row("cargo_recovered",van="2:1")]
        for event in rows[4:]: event["van"]="2:1"
        result=verifier.verify(rows)
        self.assertTrue(result["passed"],result["errors"])

    def test_replacement_van_must_confirm_its_own_delivery(self):
        rows = delivered_trace()
        rows[3:3] = [row("recovery_dispatched", van="2:1"), row("cargo_recovered", van="2:1")]
        for event in rows[5:]:
            event["van"] = "2:1"
        self.assertFalse(verifier.verify(rows)["passed"])

    def test_delivery_cannot_change_target_or_frame_after_preflight(self):
        for change in ({"target": "4:1"}, {"frame": 11}):
            with self.subTest(change=change):
                trace = delivered_trace()
                trace[3].update(change)
                self.assertFalse(verifier.verify(trace)["passed"])

    def test_pre_spawn_recovery_dispatch_can_bind_at_native_arrival(self):
        rows=delivered_trace()
        rows[2:2]=[row("recovery_dispatched",van="0:0",target="recovery"),row("cargo_recovered",van="2:1",target="recovery")]
        for event in rows[4:]: event["van"]="2:1"
        result=verifier.verify(rows)
        self.assertTrue(result["passed"],result["errors"])

    def test_replacement_must_reach_the_dispatched_recovery_target(self):
        rows=delivered_trace()
        rows[2:2]=[row("recovery_dispatched",van="0:0",target="recovery"),row("cargo_recovered",van="2:1",target="somewhere-else")]
        for event in rows[4:]: event["van"]="2:1"
        self.assertFalse(verifier.verify(rows)["passed"])

class RefundEvidenceTests(unittest.TestCase):
    def test_remote_reoffer_cannot_refund_even_without_new_pickup(self):
        result=verifier.verify_refunds([dict(eventName="returned_offer",loan="remote")],
            [dict(eventName="provider_released",caseId="remote")])
        self.assertFalse(result["passed"])
    def test_restored_remote_reoffer_cannot_refund(self):
        result=verifier.verify_refunds([], [dict(eventName="provider_released",caseId="remote")],
            dict(assets=[dict(loan="remote",reusedFrom="old",state=0,inventoryState=0)]))
        self.assertFalse(result["passed"])
    def test_ridden_refund_rejected_and_unused_source_offer_allowed(self):
        self.assertFalse(verifier.verify_refunds([], [dict(eventName="provider_pickup",caseId="ridden"),
            dict(eventName="provider_released",caseId="ridden")])["passed"])
        self.assertTrue(verifier.verify_refunds([], [dict(eventName="provider_released",caseId="unused")])["passed"])

class MissingReconciliationEvidenceTests(unittest.TestCase):
    def trace(self):
        return [row("bike_missing_ready",van="0:0",assetState=6,source="same",destination="same",sourceFleet=4,destinationFleet=4,sourceStored=3,destinationStored=3,stored=3,held=1,cargo=0),
                row("bike_missing_reconciled",van="0:0",assetState=6,source="same",destination="same",sourceFleet=4,destinationFleet=4,sourceStored=4,destinationStored=4,stored=4,held=0,cargo=0)]
    def test_confirmed_missing_credit_can_reconcile_without_van(self):
        self.assertTrue(verifier.verify(self.trace(),0)["passed"])
    def test_live_bike_cannot_receive_automatic_credit(self):
        rows=self.trace();rows[0]["bikeExists"]=True
        self.assertFalse(verifier.verify(rows,0)["passed"])
    def test_recovery_counters_split_and_read_older_captures(self):
        for kind, field, counter in (("activeRental", "rented", "missingRentals"),
                ("withdrawnOffer", "cleanup", "withdrawnOffers"), ("uncollectedOffer", "offered", "missingOffers")):
            for explicit in (False, True):
                rows = self.trace()
                if explicit:
                    rows[1]["recoveryKind"] = kind
                else:
                    rows[0][field], rows[1][field] = 1, 0
                result = verifier.verify(rows, 0)
                self.assertEqual(result[counter], 1)
                self.assertEqual(sum(result[k] for k in ("withdrawnOffers", "missingRentals", "missingOffers", "otherRecoveries")), 1)
        self.assertEqual(verifier.verify(self.trace(), 0)["otherRecoveries"], 1)

    def test_protected_departure_stays_rented_until_custody_is_verified(self):
        guard = row("rental_departure_protected", van="0:0", bikeExists=True,
                    assetState=0, rented=1, cargo=0)
        request = dict(guard, eventName="rental_parking_requested", frame=11)
        parked = dict(guard, eventName="rental_reparked", frame=12)
        done = dict(guard, eventName="orphan_returned", frame=13, assetState=1, rented=0, idle=1)
        for capture, pending, completed, missing in (
            ([guard], 1, 0, 0), ([guard, request, parked], 1, 0, 0),
            ([guard, request, parked, done], 0, 1, 0), ([guard, done], 0, 1, 0),
            ([guard, request, dict(guard, eventName="rental_missing", frame=12,
                                   bikeExists=False, recoveryKind="activeRental")], 0, 0, 1),
        ):
            result = verifier.verify(capture, 0)
            self.assertTrue(result["passed"], result)
            self.assertEqual((result["protectedDepartures"], result["pendingDepartures"],
                              result["recoveredDepartures"], result["missingDepartures"]),
                             (1, pending, completed, missing))
        for capture in (
            [guard, guard], [dict(guard, bikeExists=False)], [dict(guard, stationStock=True)],
            [dict(guard, assetState=1)], [dict(guard, rented=0, idle=1)],
            [guard, request, done], [guard, dict(request, asset="swapped")],
            [guard, dict(done, frame=9)], [guard, done, done], [guard, dict(done, bikeExists=False)],
            [guard, dict(done, assetState=0)], [guard, dict(done, asset="other")],
            [guard, dict(done, eventName="rental_returned")],
            [guard, request, dict(parked, eventName="rental_parking_failed"), done],
        ):
            with self.subTest(capture=capture):
                self.assertFalse(verifier.verify(capture, 0)["passed"])

    def test_parking_after_interruption_needs_a_live_matching_rental(self):
        request = row("rental_parking_requested", van="0:0", assetState=0, source="same",
                      rented=1, cargo=0, bikeExists=True)
        parked = dict(request, eventName="rental_reparked", frame=13)
        result = verifier.verify([request, parked], 0)
        self.assertTrue(result["passed"], result)
        self.assertEqual((result["interruptedParking"], result["reparkedRentals"],
                          result["pendingParking"], result["missingRentalsDetected"]), (1, 1, 0, 0))
        for invalid in ([parked], [request, request], [request, parked, parked],
                        [request, dict(parked, bikeExists=False)], [request, dict(parked, asset="other")],
                        [request, dict(parked, loan="other")], [request, dict(parked, assetState=1)],
                        [dict(request, stationStock=True)], [request, dict(parked, frame=9)]):
            with self.subTest(invalid=invalid):
                self.assertFalse(verifier.verify(invalid, 0)["passed"])
        absent = dict(parked, eventName="rental_missing", recoveryKind="activeRental", bikeExists=False)
        for events, pending, lost, parked_count in (([request], 1, 0, 0), ([request, absent], 0, 1, 0),
                ([request, parked, absent], 0, 1, 1), ([request, parked, request, parked], 0, 0, 2)):
            result = verifier.verify(events, 0)
            self.assertTrue(result["passed"], result)
            self.assertEqual((result["pendingParking"], result["missingRentalsDetected"],
                              result["reparkedRentals"]), (pending, lost, parked_count))

    def test_garage_parking_requires_one_request_on_the_same_active_loan(self):
        start = row("rental_parking_requested", van="0:0", assetState=0,
                    rented=1, cargo=0, bikeExists=True)
        garage = dict(start, eventName="rental_garage_requested", frame=11)
        end = dict(start, eventName="rental_reparked", frame=12)
        result = verifier.verify([start, garage, end], 0)
        self.assertTrue(result["passed"], result)
        self.assertEqual((result["garageParking"], result["pendingParking"],
                          result["reparkedRentals"]), (1, 0, 1))
        for rows in ([garage], [start, garage, garage], [start, dict(garage, asset="new")],
                     [start, dict(garage, loan="new")], [start, dict(garage, bikeExists=False)],
                     [start, dict(garage, frame=9)], [start, garage, dict(end, frame=10)]):
            with self.subTest(rows=rows):
                self.assertFalse(verifier.verify(rows, 0)["passed"])
        marker = dict(session="session", eventName="capture_started", frame=11,
                      pendingParking=[dict(asset="asset", loan="loan", source="source", garage=True)])
        self.assertTrue(verifier.verify([marker, end], 0)["passed"])
        self.assertFalse(verifier.verify([marker, garage], 0)["passed"])

    def test_local_parking_stock_only_returns_once_to_its_own_account(self):
        hold = row("parking_stock_held", assetState=6, stationStock=True, van="0:0",
                   tour="", held=1, cargo=0)
        release = dict(hold, eventName="parking_stock_released", stored=4, held=0, frame=11)
        marker = dict(session="session", eventName="capture_started", frame=10,
                      parkingHolds=[dict(asset="asset", loan="loan", source="source")])
        for before in (hold, marker):
            result = verifier.verify([before, release], 0)
            self.assertTrue(result["passed"], result)
            self.assertEqual((result["parkingStockReleased"], result["parkingStockPending"]), (1, 0))
            self.assertEqual(verifier.verify([before], 0)["parkingStockPending"], 1)
            for bad in (dict(release, asset="new"), dict(release, source="another"),
                        dict(release, loan="new"), dict(release, stationStock=False),
                        dict(release, tour="truck"), dict(release, van="3:1"),
                        dict(release, bikeExists=True), dict(release, assetState=4),
                        dict(release, frame=9), dict(release, nativeRecovery=True)):
                with self.subTest(bad=bad):
                    self.assertFalse(verifier.verify([before, bad], 0)["passed"])
        for rows in ([release], [hold, hold], [hold, release, release], [hold, release, hold],
                     [marker, hold], [marker, dict(hold, loan="new")],
                     [dict(marker, parkingHolds=marker["parkingHolds"] * 2)]):
            with self.subTest(rows=rows):
                self.assertFalse(verifier.verify(rows, 0)["passed"])

    def test_rental_disappearance_counted_before_dock_credit_and_only_once(self):
        detected = row("rental_missing", van="0:0", assetState=0, source="same", rented=1, cargo=0,
                       recoveryKind="activeRental")
        waiting = row("bike_missing_waiting_capacity", van="0:0", assetState=6, source="same",
                      held=1, cargo=0, recoveryKind="activeRental")
        for rows, observed, recovered in (([detected, waiting], 1, 0),
                                          ([detected, waiting] + self.trace(), 1, 1), (self.trace(), 0, 1)):
            for entry in rows:
                if entry["eventName"] == "bike_missing_reconciled":
                    entry["recoveryKind"] = "activeRental"
            result = verifier.verify(rows, 0)
            self.assertTrue(result["passed"], result["errors"])
            self.assertEqual((result["missingRentalsDetected"], result["missingRentals"]), (observed, recovered))
        # A foreign keeper can quarantine the loan during ownership remapping.
        self.assertTrue(verifier.verify([dict(detected, assetState=5)], 0)["passed"])
        for invalid in (dict(detected, assetState=4), dict(detected, rented=0, stored=4),
                        dict(detected, stationStock=True), dict(detected, loan="0:0")):
            self.assertFalse(verifier.verify([invalid], 0)["passed"])
        self.assertFalse(verifier.verify([detected, detected], 0)["passed"])
        self.assertFalse(verifier.verify([dict(detected, bikeExists=True)], 0)["passed"])

    def test_duplicate_missing_credit_rejected(self):
        rows=self.trace();rows.append(rows[-1].copy())
        self.assertFalse(verifier.verify(rows,0)["passed"])
    def test_durable_loading_intent_cannot_reconcile(self):
        rows=self.trace();rows[0]["assetState"]=3
        self.assertFalse(verifier.verify(rows,0)["passed"])


class LocalRoundEvidenceTests(unittest.TestCase):
    def dispatch(self, count=8, wait=0):
        return row("tour_dispatched", localRound=True, plannedBikes=count, batchTarget=8,
                   eligibleWaitMinutes=wait, partialWaitMinutes=5, plannedMetres=1200, tripBudgetMetres=2500)

    def test_full_load_leaves_immediately(self):
        self.assertTrue(verifier.verify([self.dispatch()], required_completed=0)["passed"])

    def test_partial_wait_and_minimum_are_enforced(self):
        for count, wait, expected in ((4, 4.9, False), (4, 5, True), (7, 5, True), (2, 99, False)):
            with self.subTest(count=count, wait=wait):
                self.assertEqual(verifier.verify([self.dispatch(count, wait)], required_completed=0)["passed"], expected)

    def test_urgent_partial_load_counts_as_a_partial_vehicle_load(self):
        event = self.dispatch(count=2)
        event.update(batchTarget=1, partialWaitMinutes=0, vehicleCapacity=16)
        result = verifier.verify([event], required_completed=0)
        self.assertTrue(result["passed"])
        self.assertEqual(result["fullLocalLoads"], 0)

    def test_complete_trip_budget_is_checked(self):
        event=self.dispatch();event["plannedMetres"]=2501
        self.assertFalse(verifier.verify([event], required_completed=0)["passed"])

    def test_arrival_must_fit_all_cargo(self):
        trace=delivered_trace();trace[2].update(localRound=True, tourCargo=8, receivingSlots=2)
        result=verifier.verify(trace)
        self.assertFalse(result["passed"])
        self.assertTrue(any("whole cargo" in error for error in result["errors"]))

    def test_incomplete_local_rounds_remain_visible(self):
        result=verifier.verify([self.dispatch()], required_completed=0)
        self.assertEqual((result["localDispatches"],result["fullLocalLoads"],result["incompleteLocalTours"]),(1,1,1))


class UsefulRedistributionTests(unittest.TestCase):
    def test_delivery_cannot_change_the_donor_flag_from_its_load_record(self):
        trace = delivered_trace()[1:]
        trace[0]["stationStock"] = True
        for event in trace:
            event.update(destination="source", sourceFleet=3, destinationFleet=3,
                         sourceStored=2, destinationStored=2)
        trace[2].update(sourceStored=3, destinationStored=3)
        result = verifier.verify(trace)
        self.assertFalse(result["passed"])
        self.assertTrue(any("loading record" in error for error in result["errors"]))

    def test_delivery_cannot_change_loan_or_source_from_its_load_record(self):
        for key in ("loan", "source"):
            with self.subTest(key=key):
                trace = delivered_trace()
                trace[2][key] = trace[3][key] = "different"
                result = verifier.verify(trace)
                self.assertFalse(result["passed"])
                self.assertTrue(any("loading record" in error for error in result["errors"]))

    def test_required_delivery_evidence_cannot_match_by_omission(self):
        for key in ("session", "loan", "source", "destination", "stationStock"):
            with self.subTest(key=key):
                trace = delivered_trace()
                for event in trace:
                    event.pop(key)
                self.assertFalse(verifier.verify(trace)["passed"])

    def test_loose_bike_load_must_match_the_source_in_its_deletion_intent(self):
        trace = delivered_trace()
        trace[0]["source"] = "different"
        result = verifier.verify(trace)
        self.assertFalse(result["passed"])
        self.assertTrue(any("deletion intent" in error for error in result["errors"]))

    def test_donor_stock_must_not_be_credited_back_as_a_successful_refill(self):
        trace=delivered_trace()[1:]
        for event in trace:
            event.update(stationStock=True,source="same-donor",destination="same-donor",sourceFleet=3,destinationFleet=3,sourceStored=2,destinationStored=2)
        trace[2].update(sourceStored=3,destinationStored=3)
        result=verifier.verify(trace)
        self.assertFalse(result["passed"])
        self.assertTrue(any("donor stock" in error.lower() for error in result["errors"]))

    def test_a_finished_rental_can_return_to_its_home_station(self):
        trace=delivered_trace()
        for event in trace:
            event.update(source="home",destination="home",sourceFleet=3,destinationFleet=3,sourceStored=2,destinationStored=2)
        trace[3].update(sourceStored=3,destinationStored=3)
        result=verifier.verify(trace)
        self.assertTrue(result["passed"],result["errors"])
