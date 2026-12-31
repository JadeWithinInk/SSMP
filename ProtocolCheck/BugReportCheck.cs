using System.IO.Compression;
using System.Text;
using Newtonsoft.Json.Linq;
using SSMP.Logging;

namespace ProtocolCheck;

internal static class BugReportCheck {
    private const string Reference = "0123456789abcdef0123456789abcdef";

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
        var draft = report.CreateDraft(true, true, "", Reference);
        var decoded = Uri.UnescapeDataString(draft.Url);
        Require(decoded.StartsWith("https://github.com/JadeWithinInk/Silksong-Multiplayer/issues/new?title=[Bug] SSMP · Bone_01&body="),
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
        var custom = report.CreateDraft(true, true, $"  {summary}  ", Reference);
        Require(custom.Url.Contains($"?title={Uri.EscapeDataString("[Bug] " + summary)}&body=") &&
                custom.Url.Count(c => c == '&') == 1 &&
                Uri.UnescapeDataString(custom.Url).Contains($"### 发生了什么\n\n{summary}\n"),
            "the summary should be encoded in the title and description");
        var description = new string('x', 41) + " and the last detail";
        Require(Uri.UnescapeDataString(report.CreateDraft(false, false, description, Reference).Url).Contains(description),
            "the GitHub draft must keep the full description beyond its short title");
        var withoutDiagnostics = report.CreateDraft(false, false, summary, Reference);
        var optOut = Uri.UnescapeDataString(withoutDiagnostics.Url);
        Require(optOut.Contains($"What happened?\n\n{summary}") && !optOut.Contains("<details>") &&
                !optOut.Contains("NetClient") && !optOut.Contains("Bone_01") && optOut.Contains($"<!-- ssmp-github:{Reference} -->") &&
                !Uri.UnescapeDataString(report.CreateDraft(true, false, "", Reference).Url).Contains("Bone_01"),
            "opting out should only keep the player-written summary and template");

        Parallel.For(0, BugReportLog.Capacity * 2, _ => {
            BugReportLog.Record(true, "12:20:00.000", "InternalComponentWithANameLongEnoughToExerciseTheUrl",
                "Unexpected error during connection:\nSystem.InvalidOperationException: ignored");
            Require(BugReportLog.Snapshot().Length <= BugReportLog.Capacity, "log exceeded its capacity");
        });
        BugReportLog.Record(false, "12:30:00.000", "LastEvent", "last");
        var events = BugReportLog.Snapshot();
        var longReport = Report(events);
        var fullSummary = new string('丝', BugReport.MaxDescriptionLength);
        var gist = new string('b', 32);
        var limited = longReport.CreateDraft(true, true, fullSummary, Reference, gist);
        var longDecoded = Uri.UnescapeDataString(limited.Url);
        Require(events.Length == BugReportLog.Capacity && !longReport.Text.Contains("12:00:00.001"), "older records were not evicted");
        Require(limited.Url.Length <= BugReport.MaxUrlLength && longDecoded.Contains("粘贴") &&
                limited.Clipboard != null && limited.Clipboard.Contains(fullSummary) &&
                limited.Clipboard.Contains("\n\n    " + string.Join("\n    ", longReport.Lines) + "\n\n"),
            "a long draft must copy all text and selected diagnostics within the browser URL budget");
        foreach (var body in new[] { longDecoded, limited.Clipboard! }) {
            Require(body.Contains($"https://gist.github.com/{gist}") && body.Contains($"<!-- ssmp-github:{Reference} -->"),
                "both versions of a draft need its link and matching reference");
        }
        var boundary = new string('a', BugReport.MaxSummaryLength - 1) + "🐛";
        Require(BugReport.Summary(boundary) == boundary[..^2] &&
                Uri.UnescapeDataString(longReport.CreateDraft(true, false, boundary, Reference).Url).Contains(boundary),
            "the title limit must preserve surrogate pairs in the complete description");
        Require(longReport.Text.Split('\n').Length == events.Length + 4, "export should retain the entire snapshot");

        var invalid = new BugReport("0.5.29", null, "Offline", path, "Bad\n<scene>", []);
        Require(!invalid.Text.Contains(path) && !invalid.Text.Contains("<scene>") && invalid.Text.Contains("Silksong: Unknown") &&
                Uri.UnescapeDataString(invalid.CreateDraft(true, true, "", Reference).Url).Contains("?title=[Bug] SSMP&body="),
            "invalid context should be omitted safely");
        CheckUpload(report);
        CheckHistory().GetAwaiter().GetResult();
        CheckRescueSummary();
        CheckGameplaySummary();
        Console.WriteLine("Bug report: diagnostics, drafts, history, Gist, local archives, opt-out, email and receipts passed.");
    }

    private static void CheckRescueSummary() {
        BugReportLog.RecordInfo("19:00:00.001", "CoopSave", "A death reached the player 7s after standing up, at (31, 49)");
        BugReportLog.RecordInfo("19:00:00.002", "CoopSave",
            "The room itself killed the player and is putting them straight back: from (31, 49)");
        BugReportLog.RecordInfo("19:00:00.003", "CoopSave",
            "Knocked out in 'PrivateScene', so lying at (31, 49) until PrivateName pulls them up");
        BugReportLog.RecordInfo("19:00:00.004", "CoopSave",
            "Not taking the news that PrivateName went down in 'PrivateScene': private-key");
        BugReportLog.Record(false, "19:00:00.005", "CoopSave", "Could not find the cocoon to show for a member");
        BugReportLog.Record(true, "19:00:00.006", "CoopSave", "Could not hold a death for a rescue:\nprivate-key");
        var events = BugReportLog.Snapshot().Where(line => line.StartsWith("19:")).Select(line => line[13..]);
        Require(events.SequenceEqual([
            "INFO CoopSave: Local death started", "INFO CoopSave: Hazard respawn", "INFO CoopSave: Local knockout",
            "INFO CoopSave: Partner down notice ignored", "WARN CoopSave: Rescue cocoon unavailable",
            "ERROR CoopSave: Rescue failed during death"
        ]), "Rescue diagnostics must distinguish death, hazard, knockout and missing cocoons without player details.");
    }

    private static void CheckGameplaySummary() {
        BugReportLog.RecordInfo("20:51:08.398", "GamePatcher",
            "Farmer Scissors grabbed the partner (Player Prefab) and goes after them through the catch");
        BugReportLog.RecordInfo("20:51:08.748", "CoopSave", "PrivateName went down in 'Greymoor_20c' (private-key)");
        BugReportLog.RecordInfo("20:51:26.088", "GamePatcher",
            "Farmer Scissors grabbed the local player and goes after them through the catch");
        foreach (var time in new[] { "20:51:32.726", "20:52:02.726", "20:52:32.730" }) {
            BugReportLog.Record(false, time, "ArenaCoop",
                "Arena 'Battle Scene' has been on wave 3 with 3 enemy(s) left for 30 seconds without one dying, as the player whose game runs the enemies");
            BugReportLog.Record(false, time, "ArenaCoop", "  wave 3: 'Farmer Scissors' is on with 3 health");
            BugReportLog.Record(false, time, "ArenaCoop", "      at (34.70, 33.05, 0.01), drawn: yes, touchable: yes");
            BugReportLog.Record(false, time, "ArenaCoop", "      'Farmer Scissors' cannot be touched now, but could 0.6 s ago, so it is left as it is");
        }
        BugReportLog.RecordInfo("20:53:36.761", "ArenaCoop", "Won arena 'Battle Scene'");
        BugReportLog.Record(false, "20:53:59.333", "CoopSave", "Team quick save/load: 请等角色落地并恢复控制后再存档。");
        var lines = BugReportLog.Snapshot().Where(s => s.StartsWith("20:")).ToArray();
        var summary = string.Join("\n", lines);
        Require(lines.Length == 6 && summary.Contains("Partner grabbed") && summary.Contains("Partner down") &&
                summary.Contains("Local player grabbed") && summary.Contains("Arena won") &&
                summary.Contains("No kills for 30s") && summary.Contains("20:51:32.726-20:52:32.730") &&
                summary.Contains("x3") && summary.Contains("control"),
            "Gameplay diagnostics must distinguish grabs, group quiet arena reports and explain quick-save failure.");
        Require(!summary.Contains("PrivateName") && !summary.Contains("private-key"), "Private log text in public events.");
        BugReportLog.Record(false, "21:00:00.001", "CoopSave",
            "Team quick save/load: PrivateName · Get back on the ground and regain control before saving.");
        BugReportLog.Record(false, "21:00:00.002", "CoopSave",
            "Team quick save/load: PrivateName · 组员 · 请等角色落地并恢复控制后再存档。");
        BugReportLog.Record(false, "21:00:00.003", "CoopSave",
            "Team quick save/load: PrivateName · 请在 Boss 战外、全员存活时存档。");
        BugReportLog.Record(false, "21:00:00.004", "CoopSave",
            "Team quick save/load: Wait for everyone to enter the same room.");
        BugReportLog.Record(false, "21:00:00.005", "CoopSave", "Team quick save/load: PrivateName · private-key");
        var quick = BugReportLog.Snapshot();
        Require(quick[^4].EndsWith("Quick save blocked: waiting for ground and control (x3)") &&
                quick[^3].EndsWith("Quick save blocked: in combat or player down") &&
                quick[^2].EndsWith("Quick save/load blocked: waiting for the team") &&
                quick[^1].EndsWith("Team quick save/load failed") &&
                !quick.Any(line => line.Contains("PrivateName") || line.Contains("private-key")),
            "A guest's quick-save refusal must keep the same public reason on the host without disclosing the name.");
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
        var original = Encoding.UTF8.GetBytes("127.0.0.1\r\n2001:db8::20\nInvalidOperationException 异常\n" +
            new string('丝', 70000) + "尾行");
        using var writer = new FileStream(current, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
        writer.Write(original);
        writer.Flush();
        var logs = SessionLogFiles.Recent(folder, current);
        Require(logs.SequenceEqual([current, second, third]), "Current session or same-second ordering lost.");
        Require(SessionLogFiles.DisplayTime(second) == "12-27 11:22:33", "Duplicate log timestamp displayed incorrectly.");
        using (var upload = BugReportArchive.Gist(Reference, logs, default)) {
            var bytes = upload.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            var data = JObject.Parse(Encoding.UTF8.GetString(bytes));
            Require(upload.Headers.ContentLength == bytes.Length && upload.Headers.ContentType?.MediaType == "application/json" &&
                data.Count == 3 && data.Value<string>("id") == Reference && data.Value<bool>("consent") &&
                data["files"] is JArray { Count: 3 }, "Gist upload must only send file data, consent and a request ID.");
            for (var i = 0; i < logs.Length; i++) {
                var file = data["files"]![i]!;
                Require((string?) file["name"] == Path.GetFileName(logs[i]) &&
                    (string?) file["content"] == (i == 0 ? Encoding.UTF8.GetString(original) : File.ReadAllText(logs[i])), "Gist must preserve complete raw UTF-8 log text.");
            }
            try {
                using var invalid = BugReportArchive.Gist(Reference, logs, default, bytes.Length - 1);
                throw new InvalidOperationException("Oversized encoded Gist should fail, never truncate.");
            } catch (InvalidDataException) {
            }
        }
        foreach (var invalid in new[] { Array.Empty<string>(), [second, second], [Path.Combine(folder, "ssmp-private.log")] }) {
            try {
                using var upload = BugReportArchive.Gist(Reference, invalid, default);
                throw new InvalidOperationException("Unexpected file selection sent to Gist.");
            } catch (IOException) {
            }
        }
        Require(BugReportUpload.GistId($"{{\"id\":\"{Reference}\"}}") == Reference, "Gist response not recognized.");
        foreach (var invalid in new[] { "{}", "{\"id\":\"a/b\"}", "{\"id\":1234567890123456}" }) {
            try {
                BugReportUpload.GistId(invalid);
                throw new InvalidOperationException("Invalid Gist ID accepted.");
            } catch (HttpRequestException) {
            }
        }
        var archive = BugReportArchive.ExportZip(folder, logs, default);
        writer.Write("new line after snapshot\n"u8);
        writer.Flush();
        Require(archive.Count == 3 && File.Exists(archive.Path), "Missing logs from the archive.");
        using var zip = ZipFile.OpenRead(archive.Path!);
        Require(zip.Entries.Select(e => e.FullName).SequenceEqual(logs.Select(Path.GetFileName)), "Unexpected zip entries.");
        for (var i = 0; i < logs.Length; ++i) {
            using var stream = zip.Entries[i].Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            var expected = logs[i] == current ? original : File.ReadAllBytes(logs[i]);
            Require(bytes.ToArray().SequenceEqual(expected), "Local archive changed session log bytes.");
        }
        var limited = BugReportArchive.ExportZip(folder, logs, default, new FileInfo(archive.Path!).Length - 1);
        using var trimmed = ZipFile.OpenRead(limited.Path!);
        Require(limited.Count == 2 && trimmed.Entries[0].Name == Path.GetFileName(current), "Archive size fallback lost newest session.");
        using (var locked = new FileStream(second, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
            Require(BugReportArchive.ExportZip(folder, logs, default).Count == 2, "Locked log blocked the others.");
        }
        Require(BugReportArchive.ExportZip(folder, logs, default, 1) == (null, 0) &&
            !Directory.EnumerateFiles(folder, "*.partial").Any(), "Oversized ZIP or partial files remained.");
        File.WriteAllText(second, "[Info   :      SSMP] 20:39:00.123 [ClientManager] Scene changed from  to Menu_Title\n");
        File.WriteAllText(third, new string('x', 4 * 1024 * 1024) + "\n" + """
            [Info   :      SSMP] 20:33:34.462 [BossRoomCoop] 'Boss Scene/Coral King' plays the end of the boss of the memory 'Memory_Coral_Tower' in this game
            [Info   :      SSMP] 20:33:47.300 [BossRoomCoop] Holding back the fight of 'Boss Scene/Coral King' until every player finished its dialogue
            [Info   :      SSMP] 20:35:33.874 [ClientManager] Scene changed from Memory_Coral_Tower to Coral_Tower_01
            [Warning:      SSMP] 20:35:36.230 [CoopSave] Cleared the quick-load fade that did not finish in 'Coral_Tower_01'.
            [Info   :      SSMP] 20:35:37.000 [ClientManager] Scene changed from Coral_Tower_01 to Menu_Title
            [Info   :      SSMP] 20:35:38.005 [ChatBox] Received chat: private-token
            [Info   : Other Mod] 20:35:38.006 [ClientManager] Scene changed from Coral_Tower_01 to WrongScene
            """);
        var previous = BugReportLog.Previous(logs, current, scene => scene == "Menu_Title");
        var restarted = new BugReport("0.7.10", "1.1.33502", "Host", "Menu_Title", null, []);
        restarted.AddPrevious(previous);
        Require(restarted.Text.Contains("Previous launch") && restarted.Text.Contains("Memory_Coral_Tower") &&
                restarted.Text.Contains("Coral_Tower_01") && restarted.Text.Contains("Quick-load fade") &&
                restarted.Text.Contains("Memory boss ending") && restarted.Text.Contains("Waiting for party dialogue") &&
                !restarted.Text.Contains("WrongScene") &&
                !restarted.Text.Contains("private-token") && !restarted.Text.Contains("No recent") &&
                !restarted.CreateDraft(false, false, "", Reference).Url.Contains("Coral_Tower"),
            "After restart the public preview should identify the earlier session without adding private text.");
        Require(!Report([]).NeedsPrevious && BugReportLog.Previous([current], current, _ => false).Length == 0,
            "An earlier launch should not replace the current game or be inferred from the current log.");
        var session = Guid.NewGuid().ToString("N");
        var id = Guid.NewGuid().ToString("N");
        foreach (var diagnostics in new[] { false, true }) {
            foreach (var attach in new[] { false, true }) {
                foreach (var email in new[] { "", "Player+test@sub.example.org" }) {
                    using var content = BugReportUpload.Content(id, "描述", diagnostics ? report.Text : "", session,
                        attach ? Reference : null, email);
                    var bytes = content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                    Require(content.Headers.ContentType?.MediaType == "application/json" && bytes[0] == '{',
                        "Quick reports must send JSON metadata only, with no ZIP framing.");
                    var info = JObject.Parse(Encoding.UTF8.GetString(bytes));
                    Require((string?) info["id"] == id && (string?) info["description"] == "描述" &&
                        (string?) info["diagnostics"] == (diagnostics ? report.Text : "") &&
                        (string?) info["session"] == (attach ? session : "") && (string?) info["upload"] == (attach ? Reference : "") &&
                        info["logs"] == null && info["gist"] == null,
                        "Report choices or wire format changed.");
                    Require(email.Length == 0 ? info.Count == 5 && info["email"] == null :
                        info.Count == 6 && (string?) info["email"] == email, "Email must be optional private metadata.");
                }
            }
        }
        var domainLabel = new string('b', 63);
        var longest = $"{new string('a', 64)}@{domainLabel}.{domainLabel}.{new string('c', 57)}.org";
        Require(longest.Length == 254 && BugReportUpload.ValidEmail(longest) && BugReportUpload.ValidEmail("a@b.xn--p1ai"),
            "A valid contact address should fit at the length limit or use an ASCII international domain.");
        foreach (var bad in new[] { "a@b", "a @example.org", "a@@example.org", "a@-example.org", "a@example..org",
                     "a..b@example.org", "a@example.org\r\nBcc:b@example.org", new string('a', 65) + "@example.org",
                     "a@example.org\n", "a@foo-.org", "a@示例.org", longest + "s" }) {
            Require(!BugReportUpload.ValidEmail(bad), "Invalid recipient address accepted.");
        }
        Require(BugReportUpload.Receipt(201, "{\"issue\":260}") == (260, "", false) &&
            BugReportUpload.Receipt(202, "{\"issue\":0,\"receipt\":\"abcdef1234567890\"}") == (0, "abcdef1234567890", false) &&
            BugReportUpload.Receipt(200, "{\"issue\":260,\"email\":false}") == (260, "", true) &&
            BugReportUpload.Receipt(202, "{\"issue\":0,\"receipt\":\"abcdef1234567890\",\"email\":false}") ==
                (0, "abcdef1234567890", true), "Email availability must not change the issue or pending reference.");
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

    private static async Task CheckHistory() {
        var temp = Directory.CreateTempSubdirectory("ssmp-history-");
        try {
            await CheckHistory(temp.FullName);
        } finally {
            temp.Delete(true);
        }
    }

    private static async Task CheckHistory(string folder) {
        const string id = "0123456789abcdef0123456789abcdef";
        const string receipt = "0123456789abcdef";
        var history = new BugReportHistory(folder);
        history.Record("快速", false, 12, "");
        history.Record("等待中", false, 0, receipt);
        history.Record("草稿", true, 0, id);
        history.Record("草稿", true, 0, id);
        history.Record("错误标识", true, 0, "private-token");
        history = new BugReportHistory(folder);
        Require(history.Entries.Count == 3 && history.Entries[0].Title == "草稿" &&
            history.Entries[0].CreatedUtc.Kind == DateTimeKind.Utc && history.Entries[0].Closed == null,
            "History must persist only valid, distinct reports, newest first.");

        static object Issue(int number, string body, string state = "open", string repo = "JadeWithinInk/Silksong-Multiplayer") =>
            new { number, body, state, html_url = $"https://github.com/{repo}/issues/{number}" };
        var issues = JArray.FromObject(new object[] {
            Issue(12, "", "closed"),
            Issue(13, $"<!-- ssmp-report:{receipt} -->"),
            Issue(14, $"<!-- ssmp-github:{id} -->", repo: "Other/SSMP"),
            Issue(15, $"ssmp-github:{id}"),
            new { number = 16, body = $"<!-- ssmp-github:{id} -->", state = "open",
                html_url = "https://github.com/JadeWithinInk/Silksong-Multiplayer/issues/16", pull_request = new { } }
        });
        history = new BugReportHistory(folder, (_, _) => Task.FromResult(issues.ToString()));
        Require(await history.RefreshAsync(default) && history.Entries[0].Issue == 0 &&
            history.Entries[1].Issue == 13 && history.Entries[1].Closed == false && history.Entries[2].Closed == true,
            "Only matching repository issues and exact report comments may update history.");
        issues.Add(JObject.FromObject(Issue(17, $"<!-- ssmp-github:{id} -->")));
        Require(await history.RefreshAsync(default), "History refresh failed.");
        history.Record("草稿", true, 0, id);
        history = new BugReportHistory(folder, (_, _) => throw new HttpRequestException());
        Require(!await history.RefreshAsync(default) && history.Entries.Count == 3 && history.Entries[0].Issue == 17 &&
            history.Entries[0].Closed == false, "Offline refresh or retry lost a resolved draft.");

        var response = new TaskCompletionSource<string>();
        history = new BugReportHistory(folder, (_, _) => response.Task);
        var refresh = history.RefreshAsync(default);
        Require(history.Clear(), "Unable to clear history.");
        issues[0]!["state"] = "open";
        response.SetResult(issues.ToString());
        await refresh;
        Require(new BugReportHistory(folder).Entries.Count == 0, "A late refresh undid clear.");
        for (var i = 1; i <= 51; i++) history.Record("反馈", false, i, "");
        var saved = new BugReportHistory(folder).Entries;
        Require(saved.Count == 50 && saved[0].Issue == 51 && saved[^1].Issue == 2, "History limit changed.");
        var pages = 0;
        var pageBody = JArray.FromObject(Enumerable.Range(100, 100).Select(i => Issue(i, ""))).ToString();
        history = new BugReportHistory(folder, (page, _) => {
            Require(page == ++pages, "Expected sequential GitHub pages.");
            return Task.FromResult(pageBody);
        });
        Require(await history.RefreshAsync(default) && pages == 3, "History must bound requests for old reports.");
        using var cancellation = new CancellationTokenSource();
        history = new BugReportHistory(folder, (_, _) => {
            cancellation.Cancel();
            return Task.FromResult(issues.ToString());
        });
        try {
            await history.RefreshAsync(cancellation.Token);
            throw new InvalidOperationException("Canceled refresh completed.");
        } catch (OperationCanceledException) {
            Require(history.Entries.Single(entry => entry.Issue == 12).Closed == null, "Canceled refresh changed state.");
        }
        File.WriteAllText(Directory.GetFiles(folder).Single(), "{");
        Require(new BugReportHistory(folder).Entries.Count == 0, "Broken history must not prevent feedback.");
    }
}
