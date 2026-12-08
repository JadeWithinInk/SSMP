import csv
import tempfile
import unittest
from pathlib import Path

from summarize_combat import summarize
from compare_combat_windows import compare


class CombatSummaryTest(unittest.TestCase):
    def test_local_windows_with_unsynchronized_clocks(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "markers.csv"
            path.write_text(
                "topology,object,action,attempt,role,warning_ms,first_damageable_ms,damage_evidence\n"
                "relay,boss,dash,1,host,100,350,probe frame 17\n"
                "relay,boss,dash,1,guest,4000,4200,probe frame 55\n"
                "relay,boss,dash,2,host,1300,1290,probe frame 117\n"
                "relay,boss,dash,2,guest,5000,5050,\n",
                encoding="utf-8",
            )
            result = compare(path)
            self.assertEqual(result["groups"][0]["guest_minus_host_ms"]["p50"], -50)
            self.assertEqual(result["groups"][0]["undetermined_pairs"], 1)
            self.assertEqual(result["attempts"][1]["host_ms"], -10)
            self.assertIsNone(result["attempts"][1]["guest_ms"])

    def test_repeated_batches_and_incomplete_waits(self):
        with tempfile.TemporaryDirectory() as directory:
            run = Path(directory)

            def write(name, header, records):
                with (run / name).open("w", newline="", encoding="utf-8") as out:
                    writer = csv.writer(out)
                    writer.writerow(header.split())
                    writer.writerows(records)

            fsm = ["Test", 1, 'Boss/"A, B"', "Control"]
            write("templates.csv", "scene instance object_path fsm state status", [
                [*fsm, "Aim", "uninitialized"], [*fsm, "Aim", "initialized"], [*fsm, "Rush", "unreadable"]
            ])
            write("transitions.csv", "scene instance object_path fsm to_state outcome count", [
                [*fsm, "Aim", "entered", 3], [*fsm, "Aim", "entered", 7]
            ])
            self.assertIsNone(summarize(run)["b_wait"]["start_rate"])
            write("metrics.csv", "metric detail value count", [
                ["wait_candidate", "", 1, 25], ["wait_started", "", 1, 22],
                ["wait_ended_ms", "host_step", 5, 18], ["wait_ended_ms", "host_step", 10, 2],
                ["wait_aborted_ms", "exit", 600, 1], ["position_correction_units", "entry", 5, 1],
                ["position_correction_units", "step", 1.25, 1], ["capture_interval_ms", "", 5000, 2],
                ["steam_direct_sent_bytes", "", 50, 2]
            ])
            result = summarize(run)
            self.assertEqual(result["coverage"]["observed_instance_states"], 2)
            self.assertEqual(result["coverage"]["entered"], 1)
            self.assertEqual(result["transition_counts"], {"entered": 10})
            waits = result["b_wait"]
            self.assertEqual(waits["completed_ms"], {"samples": 20, "p50": 5, "p95": 10, "max": 10})
            self.assertEqual(waits["without_wait"], 3)
            self.assertEqual(waits["aborted_by_reason"], {"exit": 1})
            self.assertEqual(waits["open_at_last_flush"], 1)
            self.assertEqual(result["position_correction_by_source"]["step"]["max"], 1.25)
            self.assertEqual(result["steam_direct_payload_bytes_per_second"]["sent"], 10)


if __name__ == "__main__":
    unittest.main()
