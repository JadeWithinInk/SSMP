using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace SSMP.Logging;

internal static class CombatMetrics {
    internal readonly record struct Location(string Scene, string Instance, string Fsm, string State);

    private static readonly string[] Columns = ["metric", "scene", "instance", "fsm", "state", "detail", "value", "count"];
    private static readonly Dictionary<(string Metric, Location Location, string Detail, double Value), int> Samples =
        new();
    private static long _sent;
    private static long _received;
    private static long _previousFlush;

    internal static void Start() => _previousFlush = Stopwatch.GetTimestamp();

    internal static void Sent(int bytes) => Interlocked.Add(ref _sent, bytes);

    internal static void Received(int bytes) => Interlocked.Add(ref _received, bytes);

    internal static void Sample(string metric, Location location, string detail, double value) {
        var key = (metric, location, detail, value);
        Samples.TryGetValue(key, out var count);
        Samples[key] = count + 1;
    }

    internal static void Flush() {
        var tick = Stopwatch.GetTimestamp();
        Sample("capture_interval_ms", default, "process", (tick - _previousFlush) * 1000.0 / Stopwatch.Frequency);
        _previousFlush = tick;
        var sent = Interlocked.Exchange(ref _sent, 0);
        var received = Interlocked.Exchange(ref _received, 0);
        if (sent > 0) Sample("steam_direct_sent_bytes", default, "process", sent);
        if (received > 0) Sample("steam_direct_received_bytes", default, "process", received);
        var culture = CultureInfo.InvariantCulture;
        CombatSurvey.AppendMetrics(Columns, Samples.Select(pair => {
            var (metric, where, detail, value) = pair.Key;
            return new[] {
                metric, where.Scene ?? "", where.Instance ?? "",
                where.Fsm ?? "", where.State ?? "", detail, value.ToString("R", culture), pair.Value.ToString(culture)
            };
        }));
        Samples.Clear();
    }
}
