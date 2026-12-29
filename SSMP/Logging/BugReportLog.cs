using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SSMP.Logging;

internal static class BugReportLog {
    internal const int Capacity = 24;

    private static readonly History Current = new();

    private sealed class History {
        private readonly List<(string First, string Last, string Event, int Count)> _entries = new(Capacity);

        internal void Add(string time, string origin, string severity, string summary) {
            var source = Component.IsMatch(origin) ? origin : "SSMP";
            var item = $"{severity} {source}: {summary}";
            lock (_entries) {
                if (severity != "ERROR" && _entries.Count > 0 && _entries[^1].Event == item) {
                    _entries[^1] = (_entries[^1].First, time, item, _entries[^1].Count + 1);
                    return;
                }
                if (_entries.Count == Capacity) _entries.RemoveAt(0);
                _entries.Add((time, time, item, 1));
            }
        }

        internal string[] Snapshot() {
            lock (_entries) {
                return _entries.Select(e => e.Count == 1 ? $"{e.First} {e.Event}" :
                    $"{e.First}-{e.Last} {e.Event} (x{e.Count})").ToArray();
            }
        }
    }

    private static readonly (string Prefix, string Summary)[] Summaries = [
        ("Failed to connect due to SocketException:", "Socket error during connection"),
        ("Failed to connect due to IOException:", "I/O error during connection"),
        ("Unexpected error during connection:", "Unexpected connection error"),
        ("Error processing incoming packet:", "Incoming packet failed"),
        ("DTLS handshake timed out ", "DTLS handshake timed out"),
        ("DTLS handshake failed with exception:", "DTLS handshake failed"),
        ("MmsClient: matchmaking join failed - ", "Matchmaking join failed"),
        ("MmsJoinCoordinator: Failed to parse start punch payload:", "Invalid hole punch response"),
        ("Steam relay: the session with the host failed:", "Steam host session failed"),
        ("Steam relay: the session with ", "Steam peer session failed"),
        ("Could not start hosting on port ", "Could not start hosting"),
        ("Could not update the two-player save:", "Could not update the co-op save"),
        ("Could not finish an action of the two-player save in the menu:", "Co-op save menu action failed"),
        ("Could not report the start of boss room ", "Boss room start could not be reported"),
        ("Cleared the quick-load fade that did not finish", "Quick-load fade did not finish"),
        ("Cleared the quick-load return fade that did not finish", "Quick-load return fade did not finish"),
        ("Could not find the cocoon to show for a member", "Rescue cocoon unavailable"),
        ("Could not hold a death for a rescue:", "Rescue failed during death"),
    ];

    private static readonly Regex Component = new(@"\A[A-Za-z_][A-Za-z0-9_.]{0,55}\z", RegexOptions.CultureInvariant);
    private static readonly Regex ExceptionType = new(
        @"(?m)(?:^|: )(?:System\.(?:IO\.|Net\.Sockets\.|Threading\.Tasks\.)?|UnityEngine\.)(ArgumentException|ArgumentNullException|FileNotFoundException|IOException|InvalidOperationException|MissingMethodException|NullReferenceException|ObjectDisposedException|OperationCanceledException|SocketException|TaskCanceledException|TimeoutException|TypeLoadException|UnityException)(?=[:\r\n]|\z)",
        RegexOptions.CultureInvariant
    );

    private static readonly Regex QuietBattle = new(
        @"\AArena '.+' has been on wave ([0-9]{1,4}) with ([0-9]{1,4}) enemy\(s\) left for 30 seconds without one dying,",
        RegexOptions.CultureInvariant);

    private static string? Info(string origin, string message) => message switch {
        "DTLS connection timed out" => "DTLS connection timed out",
        "Connection to server timed out, moving to main menu" => "Server connection timed out",
        _ when origin == "ArenaCoop" && message.StartsWith("Won arena '", StringComparison.Ordinal) => "Arena won",
        _ when origin == "GamePatcher" && message.EndsWith("and goes after them through the catch", StringComparison.Ordinal)
            => message.Contains(" grabbed the local player ") ? "Local player grabbed" : "Partner grabbed",
        _ when origin == "BossRoomCoop" && message.Contains(" plays the end of the boss of the memory '") => "Memory boss ending",
        _ when origin == "BossRoomCoop" && message.StartsWith("Holding back the fight of '", StringComparison.Ordinal)
            => "Waiting for party dialogue",
        _ when origin == "CoopSave" && message.StartsWith("A death reached the player ", StringComparison.Ordinal) => "Local death started",
        _ when origin == "CoopSave" && message.StartsWith("The room itself killed the player and is putting them straight back:", StringComparison.Ordinal)
            => "Hazard respawn",
        _ when origin == "CoopSave" && message.StartsWith("Knocked out in '", StringComparison.Ordinal) => "Local knockout",
        _ when origin == "CoopSave" && message.StartsWith("Not taking the news that ", StringComparison.Ordinal) &&
            message.Contains(" went down in '") => "Partner down notice ignored",
        _ when origin == "CoopSave" && message.StartsWith("Spawned rescue cocoon ", StringComparison.Ordinal) => "Rescue cocoon spawned",
        _ when origin == "CoopSave" && message.StartsWith("Waiting for ", StringComparison.Ordinal) &&
            message.Contains(" to open the cocoon in '") => "Local player down",
        _ when origin == "CoopSave" && message.Contains(" went down in '") &&
            !message.StartsWith("Not taking the news", StringComparison.Ordinal) => "Partner down",
        _ when origin == "CoopSave" && message.StartsWith("Pulled back up after a death", StringComparison.Ordinal) => "Rescued",
        _ => null
    };

    internal static void RecordInfo(string timestamp, string origin, string message) {
        if (Info(origin, message) is { } summary) Current.Add(timestamp, origin, "INFO", summary);
    }

    internal static void Record(bool error, string timestamp, string origin, string message) {
        Record(Current, error, timestamp, origin, message);
    }

    private static void Record(History history, bool error, string timestamp, string origin, string message) {
        const string quick = "Team quick save/load: ";
        if (origin == "CoopSave" && message.StartsWith(quick, StringComparison.Ordinal)) {
            const string separator = " · ";
            var split = message.LastIndexOf(separator, StringComparison.Ordinal);
            var reason = message.Substring(split < quick.Length ? quick.Length : split + separator.Length);
            var refusal = reason switch {
                "请等角色落地并恢复控制后再存档。" or "Get back on the ground and regain control before saving."
                    => "Quick save blocked: waiting for ground and control",
                "请在 Boss 战外、全员存活时存档。" or "Save outside the boss fight with everyone alive."
                    => "Quick save blocked: in combat or player down",
                "请等全队进入同一个房间。" or "Wait for everyone to enter the same room."
                    => "Quick save/load blocked: waiting for the team",
                _ => "Team quick save/load failed"
            };
            history.Add(timestamp, origin, error ? "ERROR" : "WARN", refusal);
            return;
        }
        if (!error && origin == "ArenaCoop") {
            if (QuietBattle.Match(message) is { Success: true } match) {
                history.Add(timestamp, origin, "WARN", $"No kills for 30s (wave index {match.Groups[1]}, {match.Groups[2]} left)");
                return;
            }
            if (message.StartsWith("  wave ", StringComparison.Ordinal) || message.StartsWith("      at ", StringComparison.Ordinal) ||
                message.StartsWith("      '", StringComparison.Ordinal) && message.Contains(" cannot be touched now,")) return;
        }
        var summary = error ? "Error" : "Warning";
        foreach (var (prefix, description) in Summaries) {
            if (message.StartsWith(prefix, StringComparison.Ordinal)) {
                summary = description;
                break;
            }
        }

        var type = ExceptionType.Match(message, 0, System.Math.Min(message.Length, 512));
        var detail = type.Success ? $" ({type.Groups[1].Value})" : "";
        history.Add(timestamp, origin, error ? "ERROR" : "WARN", summary + detail);
    }

    internal static string[] Snapshot() => Current.Snapshot();

    private static readonly Regex LogLine = new(
        @"\A\[(Info|Warning|Error) *: *SSMP\] ([0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3}) \[([A-Za-z_][A-Za-z0-9_.]{0,55})\] (.*)\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex SceneChange = new(
        @"\AScene changed from ([A-Za-z0-9_]{0,64}) to ([A-Za-z][A-Za-z0-9_]{0,63})\z", RegexOptions.CultureInvariant);

    internal static string[] Previous(string[] logs, string? current, Func<string, bool> nonGameplay) {
        const int tailBytes = 4 * 1024 * 1024;
        foreach (var path in logs) {
            if (path == current || !SessionLogFiles.IsSession(path, out _, out _)) continue;
            try {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (file.Length > tailBytes) file.Seek(-tailBytes, SeekOrigin.End);
                using var reader = new StreamReader(file);
                var history = new History();
                var scenes = new List<string>(2);
                while (reader.ReadLine() is { } line) {
                    if (line.Length > 2048 || LogLine.Match(line) is not { Success: true } match) continue;
                    var level = match.Groups[1].Value;
                    var time = match.Groups[2].Value;
                    var origin = match.Groups[3].Value;
                    var message = match.Groups[4].Value;
                    if (level != "Info") {
                        Record(history, level == "Error", time, origin, message);
                    } else if (origin == "ClientManager" && SceneChange.Match(message) is { Success: true } change) {
                        foreach (var scene in new[] { change.Groups[1].Value, change.Groups[2].Value }) {
                            if (scene.Length == 0 || scene == "Quit_To_Menu" || nonGameplay(scene) || scenes.LastOrDefault() == scene) continue;
                            if (scenes.Count == 2) scenes.RemoveAt(0);
                            scenes.Add(scene);
                        }
                    } else if (Info(origin, message) is { } summary) {
                        history.Add(time, origin, "INFO", summary);
                    }
                }
                var events = history.Snapshot();
                if (scenes.Count == 0 && events.Length == 0) continue;
                var heading = $"Previous launch {SessionLogFiles.DisplayTime(path)}";
                if (scenes.Count > 0) heading += ": " + string.Join(" -> ", scenes);
                return [heading, .. events.Skip(System.Math.Max(0, events.Length - 6)).Select(e => "Previous " + e)];
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            }
        }
        return [];
    }
}
