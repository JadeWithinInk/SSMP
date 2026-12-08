extern alias production;
using System.Diagnostics;
using Location = production::SSMP.Logging.CombatMetrics.Location;
using Waits = production::SSMP.Logging.CombatSurveyWaits<string>;

namespace ProtocolCheck;

internal static class CombatSurveyWaitCheck {
    internal static void Run() {
        var samples = new List<(string Metric, Location Where, string Detail, double Value)>();
        var waits = new Waits((metric, where, detail, value) => samples.Add((metric, where, detail, value)));
        var aim = new Location("Boss", "1", "Control", "Aim");
        var next = aim with { State = "Charge" };
        var other = aim with { Instance = "2" };
        var second = Stopwatch.Frequency;
        waits.Candidate("a", aim, false, 0);
        waits.Candidate("a", aim, true, second);
        waits.Candidate("a", aim, true, 2 * second);
        waits.Finish("a", "host_step", 3 * second);
        waits.Finish("a", "local_transition", 3 * second);
        waits.Candidate("a", aim, true, 3 * second);
        waits.Candidate("a", next, true, 4 * second);
        waits.Candidate("b", other, true, 4 * second);
        waits.Reset("role_changed", 5 * second);
        waits.Reset("scene_exit", 6 * second);
        waits.Candidate("a", aim, true, 7 * second);
        waits.Reset("disconnect", 9 * second);
        waits.Finish("a", "host_step", 10 * second);
        waits.Candidate("a", aim, true, 11 * second);
        waits.Reset("scene_exit", 12 * second);
        if (waits.Pending.Count != 0 || samples.Count != 19 ||
            samples.Count(s => s.Metric == "wait_candidate") != 7 ||
            samples.Count(s => s.Metric == "wait_started") != 6 ||
            !samples.Contains(("wait_ended_ms", aim, "host_step", 2000)) ||
            !samples.Contains(("wait_aborted_ms", aim, "local_transition", 1000)) ||
            !samples.Contains(("wait_aborted_ms", next, "role_changed", 1000)) ||
            !samples.Contains(("wait_aborted_ms", other, "role_changed", 1000)) ||
            !samples.Contains(("wait_aborted_ms", aim, "disconnect", 2000)) ||
            !samples.Contains(("wait_aborted_ms", aim, "scene_exit", 1000))) {
            throw new InvalidOperationException("Combat survey wait candidates, interruptions or durations changed.");
        }
        Console.WriteLine("Combat survey wait lifecycle passed.");
    }
}
