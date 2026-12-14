using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace SSMP.Util;

internal sealed class ReleaseEntry {
    public string Version { get; set; } = "";
    public string Date { get; set; } = "";
    public List<ReleaseSection> Sections { get; set; } = new();

    internal IEnumerable<string> Highlights() {
        var lines = Sections.Count == 1
            ? Sections[0].Lines
            : Sections.Select(section => section.Title.Length > 0 ? section.Title : section.Lines[0]);
        foreach (var line in lines.Take(3)) {
            var sentence = line.Split('。')[0];
            yield return sentence.Length > 26 ? sentence.Substring(0, 25) + "…" : sentence;
        }
    }
}

internal sealed class ReleaseSection {
    public string Title { get; set; } = "";
    public List<string> Lines { get; set; } = new();
}

internal static class ReleaseFeed {
    private const string Repository = "JadeWithinInk/SSMP";
    private const string LatestUrl = $"https://api.github.com/repos/{Repository}/releases/latest";
    private const string Number = @"[0-9]+\.[0-9]+\.[0-9]+";
    private static readonly Regex Header = new($@"^## \[({Number})\] - ([0-9]{{4}}-[0-9]{{2}}-[0-9]{{2}})$");
    private static readonly Regex Link = new(@"\[([^\[\]]+)\]\([^)]+\)");

    internal static List<ReleaseEntry> Bundled() {
        using var stream = typeof(ReleaseFeed).Assembly.GetManifestResourceStream("SSMP.CHANGELOG.md");
        if (stream == null) return new();
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), ModVersion.Short);
    }

    internal static List<ReleaseEntry> Parse(string markdown, string ceiling) {
        var releases = new Dictionary<Version, ReleaseEntry>();
        if (!Version.TryParse(ceiling, out var limit)) return new();

        ReleaseEntry? entry = null;
        ReleaseSection? section = null;
        using var reader = new StringReader(markdown);
        while (reader.ReadLine() is { } raw) {
            var line = raw.TrimEnd();
            if (line.StartsWith("## ", StringComparison.Ordinal)) {
                entry = null;
                section = null;
                var match = Header.Match(line);
                if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var version) || version > limit ||
                    !DateTime.TryParseExact(match.Groups[2].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out _)) continue;
                entry = new ReleaseEntry { Version = version.ToString(), Date = match.Groups[2].Value };
                if (!releases.TryAdd(version, entry)) throw new InvalidDataException("Duplicate release version.");
                continue;
            }
            if (entry == null) continue;
            if (line.StartsWith("### ", StringComparison.Ordinal)) {
                section = new ReleaseSection { Title = PlainText(line.Substring(4)) };
            } else if (line.StartsWith("- ", StringComparison.Ordinal)) {
                var text = PlainText(line.Substring(2));
                if (text.Length == 0) continue;
                section ??= new ReleaseSection();
                if (section.Lines.Count == 0) entry.Sections.Add(section);
                section.Lines.Add(text);
            }
        }
        return releases.Where(pair => pair.Value.Sections.Count > 0)
            .OrderByDescending(pair => pair.Key).Take(5).Select(pair => pair.Value).ToList();
    }

    private static string PlainText(string line) {
        var text = Link.Replace(line, match => {
            var label = match.Groups[1].Value;
            return label[0] == '#' && int.TryParse(label.Substring(1), out _) ? "" : label;
        });
        return text.Replace("`", "").Replace("**", "").Replace('<', '＜').Replace('>', '＞').Trim();
    }

    internal static string PublishedVersion(string json) {
        var release = JObject.Parse(json);
        var tag = release.Value<string>("tag_name") ?? "";
        if (release.Value<bool?>("draft") != false || release.Value<bool?>("prerelease") != false ||
            !Regex.IsMatch(tag, $@"^v{Number}\z") || !Version.TryParse(tag.Substring(1), out var version) ||
            tag != $"v{version}" || release["assets"] is not JArray assets) {
            throw new InvalidDataException("Invalid SSMP release.");
        }

        var package = $"silksong-coop-mod-{version}.zip";
        var url = $"https://github.com/{Repository}/releases/download/{tag}/{package}";
        var asset = assets.OfType<JObject>().SingleOrDefault(item => item.Value<string>("name") == package);
        if (asset == null || asset.Value<string>("state") != "uploaded" || asset.Value<long?>("size") is not > 0 ||
            asset.Value<string>("browser_download_url") != url ||
            !Regex.IsMatch(asset.Value<string>("digest") ?? "", @"^sha256:[a-f0-9]{64}\z")) {
            throw new InvalidDataException("The SSMP release package is unavailable.");
        }
        return version.ToString();
    }

    internal static List<ReleaseEntry> FromReleaseNotes(string json, string latest) {
        var release = JObject.Parse(json);
        var date = release.Value<DateTime?>("published_at")?.ToUniversalTime().AddHours(8);
        var body = (release.Value<string>("body") ?? "").Replace("\r\n", "\n");
        var marker = "### 这一版的改动\n";
        var start = body.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0 || date == null) return new();
        var changes = body.Substring(start + marker.Length).Split(new[] { "\n---" }, 2, StringSplitOptions.None)[0];
        var markdown = $"## [{latest}] - {date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}\n" +
            changes.Replace("#### ", "### ");
        var parsed = Parse(markdown, latest);
        if (parsed.Count == 0 || parsed[0].Version != latest) return new();
        return parsed.Take(1).Concat(Bundled().Where(entry => entry.Version != latest)).Take(5).ToList();
    }

    internal static async Task<List<ReleaseEntry>> FetchAsync(CancellationToken token) {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) {
            MaxResponseContentBufferSize = 512 * 1024
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SSMP-Updater");

        async Task<string> ReadAsync(string url) {
            using var response = await http.GetAsync(url, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }

        var json = await ReadAsync(LatestUrl).ConfigureAwait(false);
        var latest = PublishedVersion(json);
        if (latest == ModVersion.Short) {
            var bundled = Bundled();
            if (bundled.Count > 0 && bundled[0].Version == latest) return bundled;
        }
        var url = $"https://raw.githubusercontent.com/{Repository}/refs/tags/v{latest}/CHANGELOG.md";
        try {
            var entries = Parse(await ReadAsync(url).ConfigureAwait(false), latest);
            if (entries.Count > 0 && entries[0].Version == latest) return entries;
        } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) {
            token.ThrowIfCancellationRequested();
        }
        var fallback = FromReleaseNotes(json, latest);
        if (fallback.Count > 0) return fallback;
        throw new InvalidDataException("The SSMP changelog does not match the release.");
    }
}
