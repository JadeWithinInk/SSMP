extern alias production;

using production::SSMP.Util;

namespace ProtocolCheck;

internal static class ReleaseFeedCheck {
    internal static void Run() {
        var bundled = ReleaseFeed.Bundled();
        Require(bundled.Count == 5 && Version.Parse(bundled[0].Version) <= Version.Parse(ModVersion.Short),
            "The installed assembly should contain five published versions.");
        var markdown = """
            ## [Unreleased]
            - Not released
            ## [1.11.0] - 2026-11-01
            - Future
            ## [1.10.0] - 2026-10-01
            ### **Co-op**
            - Use `F8` [#1](https://example.invalid/pull/1)
            - Read [this](https://example.invalid) <size=99>
            ## [1.9.1] - 2026-09-31
            - Bad date
            ## [1.9.0-rc] - 2026-09-01
            - Preview
            ## Archive
            - Ignore
            """;
        markdown += "\n" + string.Join("\n", Enumerable.Range(1, 9).Select(i => $"## [1.{i}.0] - 2026-01-01\n- {i}"));
        var parsed = ReleaseFeed.Parse(markdown.ReplaceLineEndings("\r\n"), "1.10.0");
        Require(parsed.Select(e => e.Version).SequenceEqual(["1.10.0", "1.9.0", "1.8.0", "1.7.0", "1.6.0"]),
            "Only the five latest dated releases up to the ceiling should be included.");
        var notes = parsed[0].Sections.Single();
        Require(parsed[0].Date == "2026-10-01" && notes.Title == "Co-op" &&
                notes.Lines.SequenceEqual(["Use F8", "Read this ＜size=99＞"]), "Unexpected formatting in notes.");

        Require(parsed[0].Highlights().SequenceEqual(notes.Lines), "Single-section updates should preview actual changes.");
        const string release = """
            {
              "tag_name":"v1.10.0","draft":false,"prerelease":false,
              "assets":[{
                "name":"silksong-coop-mod-1.10.0.zip","size":123,"state":"uploaded",
                "digest":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                "browser_download_url":"https://github.com/JadeWithinInk/Silksong-Multiplayer/releases/download/v1.10.0/silksong-coop-mod-1.10.0.zip"
              }]
            }
            """;
        const string description = """
            {"published_at":"2026-12-13T16:11:05Z","body":"Intro\n### 这一版的改动\n\n#### 内容\n- 第一条\n---\n- Footer"}
            """;
        var fallback = ReleaseFeed.FromReleaseNotes(description, "99.1.0");
        Require(fallback.Count == 5 && fallback[0].Version == "99.1.0" && fallback[0].Date == "2026-12-14" &&
            fallback[0].Sections.Single().Title == "内容" && fallback[0].Sections.Single().Lines.Single() == "第一条" &&
            fallback[1].Version == bundled[0].Version && ReleaseFeed.FromReleaseNotes("{}", "99.1.0").Count == 0,
            "Release description fallback must exclude installation instructions and preserve installed history.");
        Require(ReleaseFeed.PublishedVersion(release) == "1.10.0", "The official release should pass.");
        foreach (var invalid in new[] {
            release.Replace("draft\":false", "draft\":true"),
            release.Replace("prerelease\":false", "prerelease\":true"),
            release.Replace("v1.10.0", "v1.10.0-rc"),
            release.Replace("JadeWithinInk", "unknown"),
            release.Replace("Silksong-Multiplayer", "SSMP"),
            release.Replace("uploaded", "starter"),
            release.Replace(".zip", ".tar.gz"),
            release.Replace("sha256:", "missing:"),
            release.Replace("123,", "0,")
        }) {
            try {
                ReleaseFeed.PublishedVersion(invalid);
                throw new InvalidOperationException("A non-release or invalid package was accepted.");
            } catch (InvalidDataException) { }
        }
        Console.WriteLine("Release feed: bundled changelog, version ordering, text cleanup and package checks passed.");
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
