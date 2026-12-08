import json
import tempfile
import unittest
from pathlib import Path

from compare_combat_locks import compare


def sample(attempt="1", motion="steady"):
    return {
        "scene": "Coral Tower", "object": "Jellyfish", "action": "Dash", "attempt": attempt,
        "topology": "direct", "motion": motion, "unit": "world_unit",
        "coordinate_evidence": "Both captures use the same debug world-space axes and origin.",
        "clock_drift_ppm": 0, "speed_limit_per_s": 10,
        "speed_evidence": "Controlled target has a 10 world-unit/s speed cap.", "track_time_error_ms": 0,
        "lock": {"host_ms": 600, "time_error_ms": 0, "x": 0, "y": 0, "position_error": 0,
                 "evidence": "Direction lock and target point in the host debug capture."},
        "anchors": [
            {"id": "first", "host_ms": 100, "guest_ms": 5000, "host_error_ms": 0, "guest_error_ms": 0,
             "evidence": "Shared external marker A in both captures."},
            {"id": "last", "host_ms": 1100, "guest_ms": 6000, "host_error_ms": 0, "guest_error_ms": 0,
             "evidence": "Shared external marker B in both captures."},
        ],
        "trajectory": [
            {"guest_ms": 5000, "x": 0, "y": 0, "position_error": 0},
            {"guest_ms": 6000, "x": 0, "y": 0, "position_error": 0},
        ],
    }


class CombatLocksTest(unittest.TestCase):
    def compare(self, *samples):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "markers.json"
            path.write_text(json.dumps({"samples": samples}), encoding="utf-8")
            return compare(path)

    def assert_undetermined(self, observation):
        result, = self.compare(observation)["attempts"]
        self.assertEqual(result["status"], "undetermined")
        self.assertTrue(result["reason"])
        self.assertIsNone(result["distance"])

    def test_unobserved_motion_between_identical_positions(self):
        run = sample(motion="reverse")
        result, = self.compare(run)["attempts"]
        self.assertEqual(result["status"], "bounded")
        self.assertEqual(result["guest_time_ms"], [5500, 5500])
        self.assertEqual(result["distance"], [0, 5])

    def test_clocks_can_move_independently_without_changing_distance(self):
        run = sample()
        before, = self.compare(run)["attempts"]
        run["lock"]["host_ms"] += 30000
        for anchor in run["anchors"]:
            anchor["host_ms"] += 30000
            anchor["guest_ms"] += 42
        for point in run["trajectory"]:
            point["guest_ms"] += 42
        after, = self.compare(run)["attempts"]
        self.assertEqual(after["guest_time_ms"], [t + 42 for t in before["guest_time_ms"]])
        self.assertEqual(after["distance"], before["distance"])

    def test_lock_and_trajectory_position_uncertainty(self):
        run = sample()
        run["lock"].update(x=3, y=4, position_error=0.5)
        run["trajectory"].insert(1, {"guest_ms": 5500, "x": 0, "y": 0, "position_error": 0.25})
        result, = self.compare(run)["attempts"]
        self.assertEqual(result["status"], "bounded")
        self.assertAlmostEqual(result["distance"][0], 4.25)
        self.assertAlmostEqual(result["distance"][1], 5.75)

    def test_anchor_uncertainty_covers_the_whole_lock_window(self):
        run = sample()
        for anchor in run["anchors"]:
            anchor.update(host_error_ms=5, guest_error_ms=3)
        run["lock"]["time_error_ms"] = 2
        result, = self.compare(run)["attempts"]
        self.assertEqual(result["guest_time_ms"], [5490, 5510])
        run["trajectory"][0]["guest_ms"] = 5500
        self.assert_undetermined(run)

    def test_observed_reversal_midpoint_and_separate_same_named_attempts(self):
        first = sample("first", "reverse")
        second = sample("second", "reverse")
        for run, x in [(first, 4), (second, 0)]:
            run["trajectory"].insert(1, {"guest_ms": 5500, "x": x, "y": 0, "position_error": 0})
        report = self.compare(first, second)
        self.assertEqual({r["attempt"]: r["distance"] for r in report["attempts"]},
                         {"first": [4, 4], "second": [0, 0]})
        group, = report["groups"]
        self.assertEqual(group["bounded"], 2)
        self.assertEqual(group["undetermined"], 0)

    def test_bounds_contain_a_known_trajectory_with_clock_and_tracking_errors(self):
        # Controlled out-and-back path at 10 units/s, sampled by a clock 250 ppm faster.
        def guest(t):
            return 5000 + 1.00025 * t

        for t in (180, 480, 500, 520, 820):
            with self.subTest(t=t):
                run = sample(motion="reverse")
                run.update(clock_drift_ppm=300, track_time_error_ms=8)
                run["lock"].update(host_ms=100 + t + 2, time_error_ms=3, x=0.03, y=-0.04, position_error=0.05)
                run["anchors"][0].update(guest_ms=guest(0) + 1, guest_error_ms=1)
                run["anchors"][1].update(guest_ms=guest(1000) - 1, guest_error_ms=1)
                run["trajectory"] = [
                    {"guest_ms": guest(at) + jitter, "x": 0.008 * min(at, 1000 - at) + 0.08,
                     "y": 0.006 * min(at, 1000 - at) - 0.06, "position_error": 0.11}
                    for at, jitter in [(0, 7), (200, -3), (500, 5), (800, -6), (1000, -8)]
                ]
                result, = self.compare(run)["attempts"]
                self.assertEqual(result["status"], "bounded")
                distance = 0.01 * min(t, 1000 - t)
                self.assertLessEqual(result["distance"][0], distance)
                self.assertLessEqual(distance, result["distance"][1])
                self.assertLessEqual(result["guest_time_ms"][0], guest(t))
                self.assertLessEqual(guest(t), result["guest_time_ms"][1])

    def test_missing_anchor_and_missing_evidence(self):
        for field in ("anchors", "speed_evidence", "coordinate_evidence"):
            with self.subTest(field=field):
                run = sample()
                run[field] = [] if field == "anchors" else ""
                self.assert_undetermined(run)

    def test_non_finite_negative_and_impossible_observations(self):
        for field, value in [("x", float("inf")), ("host_ms", float("nan")), ("position_error", -1)]:
            with self.subTest(field=field):
                run = sample()
                run["lock"][field] = value
                self.assert_undetermined(run)
        run = sample()
        run["trajectory"][1]["x"] = 100
        self.assert_undetermined(run)

    def test_imprecise_middle_point_cannot_hide_impossible_endpoint_speed(self):
        run = sample()
        run["trajectory"][1]["x"] = 20
        run["trajectory"].insert(1, {"guest_ms": 5500, "x": 10, "y": 0, "position_error": 10})
        self.assert_undetermined(run)

    def test_missing_motion_category_is_not_a_successful_sample(self):
        report = self.compare(sample(motion="steady"))
        self.assertFalse(any(group["motion"] == "reverse" and group["bounded"] for group in report["groups"]))
        empty = self.compare()
        self.assertEqual(empty["attempts"], [])
        self.assertEqual(empty["groups"], [])

    def test_duplicate_trajectory_times_and_conflicting_anchors(self):
        run = sample()
        run["trajectory"][1]["guest_ms"] = run["trajectory"][0]["guest_ms"]
        self.assert_undetermined(run)
        run = sample()
        run["anchors"][1]["guest_ms"] += 100
        self.assert_undetermined(run)

    def test_drift_grows_with_distance_from_a_single_anchor(self):
        run = sample()
        run["anchors"].pop()
        run["clock_drift_ppm"] = 1000
        result, = self.compare(run)["attempts"]
        self.assertEqual(result["status"], "bounded")
        low, high = result["guest_time_ms"]
        self.assertLess(low, 5500)
        self.assertGreater(high, 5500)

    def test_duplicate_attempts_cannot_overwrite_one_another(self):
        with self.assertRaises(ValueError):
            self.compare(sample(), sample())


if __name__ == "__main__":
    unittest.main()
