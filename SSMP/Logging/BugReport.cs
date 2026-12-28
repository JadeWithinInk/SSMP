using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SSMP.Logging;

internal sealed class BugReport {
    internal const int MaxUrlLength = 1900;
    internal const int MaxSummaryLength = 40;
    internal const int MaxDescriptionLength = 500;
    private const string IssueUrl = "https://github.com/JadeWithinInk/SSMP/issues/new";
    private static readonly Regex SceneName = new(@"\A[A-Za-z][A-Za-z0-9_]{0,63}\z", RegexOptions.CultureInvariant);

    private readonly string[] _context;
    private string[] _events;
    private readonly string _scene;

    internal BugReport(string mod, string? game, string connection, string? scene, string? previousScene, string[] events) {
        var context = new List<string> {
            $"SSMP: {VersionText(mod)}   Silksong: {VersionText(game)}",
            $"Connection: {connection}",
            $"Scene: {SafeScene(scene)}"
        };
        if (previousScene != null && previousScene != scene) context.Add($"Last gameplay scene: {SafeScene(previousScene)}");
        _scene = SafeScene(previousScene ?? scene);
        _context = context.ToArray();
        _events = events;
    }

    internal bool NeedsPrevious => _scene == "Menu_Title";

    internal void AddPrevious(string[] previous) {
        if (NeedsPrevious && previous.Length > 0) _events = [.. previous, .. _events];
    }

    private string[] Events => _events.Length == 0 ? ["No recent SSMP diagnostic events."] : _events;
    internal string[] Lines => _context.Concat(Events).ToArray();
    internal string Text => string.Join("\n", Lines);

    internal (string Url, string[] Lines, int Omitted) CreateDraft(bool chinese, bool includeDiagnostics, string summary) {
        summary = summary.Trim();
        if (summary.Length > MaxSummaryLength) summary = summary[..MaxSummaryLength];
        if (summary.Length > 0 && char.IsHighSurrogate(summary[^1])) summary = summary[..^1];
        var fallback = includeDiagnostics && _scene != "Unknown" ? $"SSMP · {_scene}" : "SSMP";
        var title = "[Bug] " + (summary.Length > 0 ? summary : fallback);
        var form = chinese
            ? $"### 发生了什么\n\n{summary}\n\n### 如何复现\n\n\n### 预期结果\n\n"
            : $"### What happened?\n\n{summary}\n\n### Steps to reproduce\n\n\n### Expected result\n\n";
        var url = $"{IssueUrl}?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(form)}";
        if (!includeDiagnostics) return (url, [], 0);

        var heading = chinese ? "SSMP 诊断" : "SSMP diagnostics";
        var prefix = url + Uri.EscapeDataString($"\n<details>\n<summary>{heading}</summary>\n\n    " +
            string.Join("\n    ", _context));
        var end = Uri.EscapeDataString("\n\n</details>");
        var note = Uri.EscapeDataString(chinese
            ? "\n\n更早的记录可从游戏中复制或导出。"
            : "\n\nOlder entries can be copied or exported from the game.");
        var events = Events;
        var entries = events.Select(line => Uri.EscapeDataString("\n    " + line)).ToArray();
        var length = prefix.Length + entries.Sum(entry => entry.Length) + end.Length;
        var omitted = 0;
        while (length > MaxUrlLength && omitted < entries.Length) {
            if (omitted == 0) length += note.Length;
            length -= entries[omitted++].Length;
        }
        if (length > MaxUrlLength) return (url, [], omitted);
        var draft = prefix + string.Concat(entries.Skip(omitted)) + (omitted > 0 ? note : "") + end;
        return (draft, _context.Concat(events.Skip(omitted)).ToArray(), omitted);
    }

    private static string VersionText(string? value) => Version.TryParse(value, out var version) ? version.ToString() : "Unknown";

    private static string SafeScene(string? scene) => scene != null && SceneName.IsMatch(scene) ? scene : "Unknown";
}
