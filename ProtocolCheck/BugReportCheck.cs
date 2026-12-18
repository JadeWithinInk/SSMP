using SSMP.Logging;

namespace ProtocolCheck;

internal static class BugReportCheck {
    internal static void Run() {
        var empty = Report([]);
        Require(empty.Text.Contains("No recent SSMP diagnostic events."), "empty diagnostics should explain missing history");

        const string secret = "private-token";
        const string ip = "2001:db8::20";
        const string steamId = "76561198000000000";
        const string room = "ABC123";
        const string path = @"C:\Users\Player\BepInEx\LogOutput.log";
        BugReportLog.Record(true, "12:00:00.001", "NetClient",
            $"Failed to connect due to SocketException:\nSystem.Net.Sockets.SocketException: {ip} {secret}\n at code in {path}");
        BugReportLog.Record(false, "12:00:00.002", "MmsJoinCoordinator",
            $"MmsJoinCoordinator: Failed to parse start punch payload: {room} {steamId} {secret}\n</details>");
        BugReportLog.Record(false, "12:00:00.003", "CoopSave", "Could not bring back the heat lamps as Player left: chat");
        BugReportLog.RecordInfo("12:00:00.004", "ClientManager", "Connection to server timed out, moving to main menu");
        BugReportLog.RecordInfo("12:00:00.005", "ChatBox", $"Received chat: {secret}");
        var report = Report(BugReportLog.Snapshot());
        var draft = report.CreateDraft(true, true, "");
        var decoded = Uri.UnescapeDataString(draft.Url);
        Require(decoded.StartsWith("https://github.com/JadeWithinInk/SSMP/issues/new?title=[Bug] SSMP · Bone_01&body="),
            "a report without a summary should identify the last gameplay scene");
        Require(decoded.Contains("### 发生了什么") && decoded.Contains("<details>"), "Chinese draft and diagnostics are missing");
        Require(decoded.Contains("Socket error during connection (SocketException)") &&
                decoded.Contains("Invalid hole punch response") && decoded.Contains("Server connection timed out"),
            "recognized diagnostics are missing");
        Require(decoded.IndexOf("</details>", StringComparison.Ordinal) == decoded.LastIndexOf("</details>", StringComparison.Ordinal),
            "unexpected Markdown from the log");
        foreach (var value in new[] { secret, ip, steamId, room, path, "Player left", "chat" }) {
            Require(!decoded.Contains(value) && !report.Text.Contains(value), $"diagnostics contain {value}");
        }

        const string summary = "切图后卡住 &body=extra #1 + 50%";
        var custom = report.CreateDraft(true, true, $"  {summary}  ");
        Require(custom.Url.Contains($"?title={Uri.EscapeDataString("[Bug] " + summary)}&body=") &&
                custom.Url.Count(c => c == '&') == 1 &&
                Uri.UnescapeDataString(custom.Url).Contains($"### 发生了什么\n\n{summary}\n"),
            "the summary should be encoded in the title and description");
        var withoutDiagnostics = report.CreateDraft(false, false, summary);
        var optOut = Uri.UnescapeDataString(withoutDiagnostics.Url);
        Require(optOut.Contains($"What happened?\n\n{summary}") && !optOut.Contains("<details>") &&
                !optOut.Contains("NetClient") && !optOut.Contains("Bone_01") && withoutDiagnostics.Lines.Length == 0 &&
                !Uri.UnescapeDataString(report.CreateDraft(true, false, "").Url).Contains("Bone_01"),
            "opting out should only keep the player-written summary and template");

        Parallel.For(0, BugReportLog.Capacity * 2, _ => {
            BugReportLog.Record(true, "12:20:00.000", "InternalComponentWithANameLongEnoughToExerciseTheUrl",
                "Unexpected error during connection:\nSystem.InvalidOperationException: ignored");
            Require(BugReportLog.Snapshot().Length <= BugReportLog.Capacity, "log exceeded its capacity");
        });
        BugReportLog.Record(false, "12:30:00.000", "LastEvent", "last");
        var events = BugReportLog.Snapshot();
        var longReport = Report(events);
        var fullSummary = new string('丝', BugReport.MaxSummaryLength);
        var limited = longReport.CreateDraft(true, true, fullSummary);
        var longDecoded = Uri.UnescapeDataString(limited.Url);
        Require(events.Length == BugReportLog.Capacity && !longReport.Text.Contains("12:00:00.001"), "older records were not evicted");
        Require(limited.Url.Length <= BugReport.MaxUrlLength && longDecoded.Contains(fullSummary) && longDecoded.Contains("LastEvent") &&
                longDecoded.Contains("更早的记录可从游戏中复制或导出"), "draft should retain recent entries within URL budget");
        Require(limited.Omitted > 0 && limited.Lines.Length + limited.Omitted == events.Length + 4 &&
                longDecoded.Contains("\n\n    " + string.Join("\n    ", limited.Lines) + "\n\n"),
            "preview should contain exactly the diagnostics included in the draft");
        var boundary = fullSummary[..^1] + "🐛";
        Require(longReport.CreateDraft(true, true, boundary).Url == longReport.CreateDraft(true, true, fullSummary[..^1]).Url,
            "the description limit should not leave a partial surrogate pair");
        Require(longReport.Text.Split('\n').Length == events.Length + 4, "export should retain the entire snapshot");

        var invalid = new BugReport("0.5.29", null, "Offline", path, "Bad\n<scene>", []);
        Require(!invalid.Text.Contains(path) && !invalid.Text.Contains("<scene>") && invalid.Text.Contains("Silksong: Unknown") &&
                Uri.UnescapeDataString(invalid.CreateDraft(true, true, "").Url).Contains("?title=[Bug] SSMP&body="),
            "invalid context should be omitted safely");
        Console.WriteLine("Bug report: title, preview, privacy, opt-out, translations, URL budget and concurrent capture passed.");
    }

    private static BugReport Report(string[] events) => new("0.5.29", "1.0.29926", "Guest · Steam relay", "Menu_Title",
        "Bone_01", events);

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
