using System;
using System.Collections.Generic;
using System.Diagnostics;
using Location = SSMP.Logging.CombatMetrics.Location;

namespace SSMP.Logging;

internal sealed class CombatSurveyWaits<TKey>(Action<string, Location, string, double> sample) where TKey : notnull {
    internal readonly record struct Wait(Location Where, long Since);

    private readonly Dictionary<TKey, Wait> _pending = new();
    internal ICollection<KeyValuePair<TKey, Wait>> Pending => _pending;

    internal void Candidate(TKey key, Location where, bool held, long tick) {
        if (_pending.TryGetValue(key, out var previous)) {
            if (previous.Where == where) return;
            Finish(key, "local_transition", tick);
        }

        sample("wait_candidate", where, "", 1);
        if (!held) return;
        _pending.Add(key, new Wait(where, tick));
        sample("wait_started", where, "", 1);
    }

    internal void Finish(TKey key, string reason, long tick) {
        if (_pending.Remove(key, out var wait)) Report(wait, reason, tick);
    }

    internal void Reset(string reason, long tick) {
        foreach (var wait in _pending.Values) Report(wait, reason, tick);
        _pending.Clear();
    }

    private void Report(Wait wait, string reason, long tick) {
        var ms = (tick - wait.Since) * 1000.0 / Stopwatch.Frequency;
        sample(reason == "host_step" ? "wait_ended_ms" : "wait_aborted_ms", wait.Where, reason, ms);
    }
}
