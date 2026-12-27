using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Newtonsoft.Json.Linq;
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
        CheckUpload(report);
        Console.WriteLine("Bug report: diagnostics, drafts, privacy, archive selection, opt-out, upload framing and receipts passed.");
    }

    private static void CheckUpload(BugReport report) {
        var temp = Directory.CreateTempSubdirectory("ssmp-feedback-");
        try {
            CheckUpload(report, temp.FullName);
        } finally {
            temp.Delete(true);
        }
    }

    private static void CheckUpload(BugReport report, string folder) {
        var now = new DateTime(2026, 12, 27, 11, 22, 33);
        var current = Path.Combine(folder, SessionLogFiles.FileName(now.AddMinutes(-1)));
        var second = Path.Combine(folder, SessionLogFiles.FileName(now, 10));
        var third = Path.Combine(folder, SessionLogFiles.FileName(now, 1));
        Require(SessionLogFiles.Recent(folder, null).Length == 0, "Empty log folder.");
        File.WriteAllText(Path.Combine(folder, "ssmp-private.log"), "unrelated");
        File.WriteAllText(Path.Combine(folder, SessionLogFiles.FileName(now)), "old");
        File.WriteAllText(second, "Username: Player\nReceived chat: private chat\nSteamID=76561198000000000");
        File.WriteAllText(third, "token=private-token\nroom=ABC123\nat C:\\Users\\Player\\x");
        using var writer = new FileStream(current, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
        writer.Write("127.0.0.1\n2001:db8::20\nInvalidOperationException 异常\n"u8);
        writer.Flush();
        var logs = SessionLogFiles.Recent(folder, current);
        Require(logs.SequenceEqual([current, second, third]), "Current session or same-second ordering lost.");
        Require(SessionLogFiles.DisplayTime(second) == "12-27 11:22:33", "Duplicate log timestamp displayed incorrectly.");
        var archive = BugReportArchive.Create(folder, logs, default);
        Require(archive.Count == 3 && File.Exists(archive.Path), "Missing logs from the archive.");
        using var zip = ZipFile.OpenRead(archive.Path!);
        Require(zip.Entries.Select(e => e.FullName).SequenceEqual(logs.Select(Path.GetFileName)), "Unexpected zip entries.");
        var text = string.Join("\n", zip.Entries.Select(entry => {
            using var reader = new StreamReader(entry.Open());
            return reader.ReadToEnd();
        }));
        foreach (var value in new[] { "private-token", "private chat", "Player", "ABC123", "76561198000000000", "127.0.0.1", "2001:db8::20" }) {
            Require(!text.Contains(value), "Log redaction missed " + value);
        }
        Require(text.Contains("InvalidOperationException 异常"), "Lost the exception.");
        var limited = BugReportArchive.Create(folder, logs, default, new FileInfo(archive.Path!).Length - 1);
        using var trimmed = ZipFile.OpenRead(limited.Path!);
        Require(limited.Count == 2 && trimmed.Entries[0].Name == Path.GetFileName(current), "Archive size fallback lost newest session.");
        using (var locked = new FileStream(second, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
            Require(BugReportArchive.Create(folder, logs, default).Count == 2, "Locked log blocked the others.");
        }
        Require(BugReportArchive.Create(folder, logs, default, 1) == (null, 0) &&
            !Directory.EnumerateFiles(folder, "*.partial").Any(), "Oversized ZIP or partial files remained.");
        var session = Guid.NewGuid().ToString("N");
        var id = Guid.NewGuid().ToString("N");
        foreach (var diagnostics in new[] { false, true }) {
            foreach (var attach in new[] { false, true }) {
                using var content = BugReportUpload.Content(id, "描述", diagnostics ? report.Text : "", session,
                    attach ? archive : (null, 0));
                var bytes = content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                var length = BinaryPrimitives.ReadInt32BigEndian(bytes);
                var info = JObject.Parse(Encoding.UTF8.GetString(bytes, 4, length));
                Require((string?) info["id"] == id && (string?) info["description"] == "描述" &&
                    (string?) info["diagnostics"] == (diagnostics ? report.Text : "") &&
                    (string?) info["session"] == (attach ? session : "") && (int?) info["logs"] == (attach ? 3 : 0) &&
                    bytes.AsSpan(length + 4).SequenceEqual(attach ? File.ReadAllBytes(archive.Path!) : Array.Empty<byte>()),
                    "Report choices or wire format changed.");
            }
        }
        Require(BugReportUpload.Receipt(201, "{\"issue\":260}") == (260, "") &&
            BugReportUpload.Receipt(202, "{\"issue\":0,\"receipt\":\"abcdef1234567890\"}") == (0, "abcdef1234567890"),
            "Created and queued responses must be distinct.");
        foreach (var status in new[] { 200, 202, 403 }) {
            try {
                BugReportUpload.Receipt(status, "{\"issue\":0,\"receipt\":\"bad\"}");
                throw new InvalidOperationException("Invalid receipt treated as a successful submission.");
            } catch (InvalidDataException) {
            }
        }
    }

    private static BugReport Report(string[] events) => new("0.5.29", "1.0.29926", "Guest · Steam relay", "Menu_Title",
        "Bone_01", events);

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
