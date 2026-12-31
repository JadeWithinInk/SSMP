using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SSMP.Logging;

internal sealed class BugReportHistory {
    private const int Limit = 50;
    private const string Repo = "JadeWithinInk/SSMP";
    private static readonly Regex Marker = new(@"<!-- (?:ssmp-github:(?<id>[0-9a-f]{32})|ssmp-report:(?<id>[0-9a-f]{16})) -->");
    private readonly string _path;
    private readonly Func<int, CancellationToken, Task<string>> _fetch;
    private readonly object _gate = new();
    private volatile Entry[] _entries = [];

    internal sealed class Entry(string title, DateTime createdUtc, bool gitHub, int issue, string reference, bool? closed) {
        public string Title { get; } = title;
        public DateTime CreatedUtc { get; } = createdUtc;
        public bool GitHub { get; } = gitHub;
        public int Issue { get; } = issue;
        public string Reference { get; } = reference;
        public bool? Closed { get; } = closed;

        internal bool Valid => Title is { Length: > 0 and <= 100 } && CreatedUtc.Kind == DateTimeKind.Utc &&
            Issue >= 0 && Reference != null && (Reference.Length == 0 ? Issue > 0 :
                Regex.IsMatch(Reference, GitHub ? @"\A[0-9a-f]{32}\z" : @"\A[0-9a-f]{16}\z"));

        internal Entry WithIssue(int number, bool? closed) =>
            new(Title, CreatedUtc, GitHub, number, Reference, closed);
    }

    internal BugReportHistory(string folder, Func<int, CancellationToken, Task<string>>? fetch = null) {
        _path = Path.Combine(folder, "feedback-history.json");
        _fetch = fetch ?? FetchAsync;
        try {
            if (!File.Exists(_path) || new FileInfo(_path).Length > 65536) return;
            var saved = JsonConvert.DeserializeObject<Entry[]>(File.ReadAllText(_path));
            if (saved != null) _entries = saved.Where(entry => entry is { Valid: true }).Take(Limit).ToArray();
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            _entries = [];
        }
    }

    internal IReadOnlyList<Entry> Entries => _entries;

    internal void Record(string title, bool github, int issue, string reference) {
        var entry = new Entry(title, DateTime.UtcNow, github, issue, reference, null);
        if (!entry.Valid) return;
        lock (_gate) {
            var index = Array.FindIndex(_entries, old => issue > 0 && old.Issue == issue ||
                reference.Length > 0 && old.Reference == reference);
            if (index < 0) {
                Save([entry, .. _entries.Take(Limit - 1)]);
            } else if (_entries[index].Issue == 0 && issue > 0) {
                var updated = _entries.ToArray();
                updated[index] = updated[index].WithIssue(issue, null);
                Save(updated);
            }
        }
    }

    private void Save(Entry[] entries) {
        _entries = entries;
        var temp = _path + ".tmp";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(temp, JsonConvert.SerializeObject(entries));
            if (File.Exists(_path)) File.Replace(temp, _path, null);
            else File.Move(temp, _path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or JsonException) {
            // A local write failure must not turn a successful submission into a retry.
        }
    }

    internal bool Clear() {
        lock (_gate) {
            try {
                File.Delete(_path + ".tmp");
                File.Delete(_path);
                _entries = [];
                return true;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return false;
            }
        }
    }

    internal async Task<bool> RefreshAsync(CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var entries = _entries;
        if (entries.Length == 0) return true;
        var states = new Dictionary<int, bool>();
        var references = new Dictionary<string, int>();
        try {
            for (var page = 1; page <= 3; page++) {
                var json = await _fetch(page, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var issues = JArray.Parse(json);
                foreach (var issue in issues.OfType<JObject>()) {
                    if (issue["pull_request"] != null || issue["number"]?.Type != JTokenType.Integer ||
                        !int.TryParse(issue["number"]!.ToString(), out var number) || number <= 0 ||
                        issue["html_url"]?.ToString() != $"https://github.com/{Repo}/issues/{number}" ||
                        issue["state"]?.ToString() is not ("open" or "closed")) continue;
                    states[number] = issue["state"]!.ToString() == "closed";
                    if (issue["body"]?.Type != JTokenType.String) continue;
                    foreach (Match match in Marker.Matches(issue["body"]!.ToString())) {
                        var id = match.Groups["id"].Value;
                        if (!references.TryAdd(id, number) && references[id] != number) references[id] = 0;
                    }
                }
                if (issues.Count < 100 || entries.All(e => states.ContainsKey(e.Issue) ||
                    e.Issue == 0 && references.ContainsKey(e.Reference))) break;
            }
        } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException) {
            token.ThrowIfCancellationRequested();
            return false;
        }

        var updated = entries.Select(entry => {
            var number = entry.Issue;
            if (number == 0) references.TryGetValue(entry.Reference, out number);
            return states.TryGetValue(number, out var closed) && (entry.Issue != number || entry.Closed != closed)
                ? entry.WithIssue(number, closed) : entry;
        }).ToArray();
        lock (_gate) {
            token.ThrowIfCancellationRequested();
            if (entries == _entries && !entries.SequenceEqual(updated)) Save(updated);
        }
        return true;
    }

    private static async Task<string> FetchAsync(int page, CancellationToken token) {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) {
            Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 8 * 1024 * 1024
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SSMP-Feedback");
        var url = $"https://api.github.com/repos/{Repo}/issues?state=all&sort=updated&direction=desc&per_page=100&page={page}";
        using var response = await client.GetAsync(url, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }
}
