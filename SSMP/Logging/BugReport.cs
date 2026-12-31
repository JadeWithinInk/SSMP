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

    internal static string Summary(string description) {
        var summary = description.Trim();
        if (summary.Length > MaxSummaryLength) summary = summary[..MaxSummaryLength];
        if (summary.Length > 0 && char.IsHighSurrogate(summary[^1])) summary = summary[..^1];
        return summary;
    }

    internal (string Url, string? Clipboard) CreateDraft(bool chinese, bool includeDiagnostics, string description,
        string reference, string? gist = null) {
        var summary = Summary(description);
        var fallback = includeDiagnostics && _scene != "Unknown" ? $"SSMP · {_scene}" : "SSMP";
        var title = "[Bug] " + (summary.Length > 0 ? summary : fallback);
        var form = chinese
            ? $"### 发生了什么\n\n{description.Trim()}\n\n### 如何复现\n\n\n### 预期结果"
            : $"### What happened?\n\n{description.Trim()}\n\n### Steps to reproduce\n\n\n### Expected result";
        if (includeDiagnostics) {
            var heading = chinese ? "SSMP 诊断" : "SSMP diagnostics";
            form += $"\n\n<details>\n<summary>{heading}</summary>\n\n    " + string.Join("\n    ", Lines) + "\n\n</details>";
        }
        var links = gist == null ? "" : $"\n\n[SSMP {(chinese ? "原始日志" : "raw logs")}](https://gist.github.com/{gist})";
        links += $"\n\n<!-- ssmp-github:{reference} -->";
        var prefix = $"{IssueUrl}?title={Uri.EscapeDataString(title)}&body=";
        var body = form + links;
        if (body.Length <= MaxUrlLength) {
            var url = prefix + Uri.EscapeDataString(body);
            if (url.Length <= MaxUrlLength) return (url, null);
        }
        var prompt = chinese ? "请全选正文并粘贴游戏已复制的完整反馈。" : "Select all in this field and paste the full report copied by SSMP.";
        return (prefix + Uri.EscapeDataString(prompt + links), body);
    }

    private static string VersionText(string? value) => Version.TryParse(value, out var version) ? version.ToString() : "Unknown";

    private static string SafeScene(string? scene) => scene != null && SceneName.IsMatch(scene) ? scene : "Unknown";
}
