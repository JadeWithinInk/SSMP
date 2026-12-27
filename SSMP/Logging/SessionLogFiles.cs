using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SSMP.Logging;

internal static class SessionLogFiles {
    internal const string FolderName = "SSMP-logs";
    internal const int DefaultKeepDays = 10;

    private const string Prefix = "ssmp-";
    private const string Extension = ".log";
    private const string DateFormat = "yyyy-MM-dd_HH-mm-ss";
    private static readonly Regex SessionName = new(
        @"\Assmp-([0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2})(?:-([2-9]|1[0-9]|2[01]))?\.log\z",
        RegexOptions.CultureInvariant);

    internal static string FileName(DateTime start, int attempt = 0) {
        var stamp = start.ToString(DateFormat, CultureInfo.InvariantCulture);
        return attempt == 0 ? $"{Prefix}{stamp}{Extension}" : $"{Prefix}{stamp}-{attempt + 1}{Extension}";
    }

    internal static string[] Recent(string folder, string? current) {
        try {
            folder = Path.GetFullPath(folder);
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return [];
            var entries = new List<(string Path, DateTime Start, int Attempt)>();
            foreach (var path in Directory.EnumerateFiles(folder, Prefix + "*" + Extension)) {
                if (IsSession(path, out var start, out var attempt)) {
                    entries.Add((path, start, attempt));
                }
            }

            return entries.OrderByDescending(entry => entry.Path == current)
                .ThenByDescending(entry => entry.Start).ThenByDescending(entry => entry.Attempt)
                .Take(3).Select(entry => entry.Path).ToArray();
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return [];
        }
    }

    internal static string DisplayTime(string path) =>
        DateTime.ParseExact(Path.GetFileName(path).Substring(Prefix.Length, DateFormat.Length), DateFormat,
            CultureInfo.InvariantCulture).ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    internal static bool IsSession(string path, out DateTime start, out int attempt) {
        var match = SessionName.Match(Path.GetFileName(path));
        start = default;
        attempt = 1;
        if (!match.Success || !DateTime.TryParseExact(match.Groups[1].Value, DateFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out start)) return false;
        if (match.Groups[2].Success) attempt = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        try {
            return (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0 &&
                   (File.GetAttributes(Path.GetDirectoryName(path)!) & FileAttributes.ReparsePoint) == 0;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    internal static int Prune(string folder, int keepDays, DateTime now) {
        var cutoff = now.AddDays(-System.Math.Max(1, keepDays));
        var removed = 0;
        foreach (var file in Directory.GetFiles(folder, Prefix + "*" + Extension)) {
            try {
                if (File.GetLastWriteTime(file) >= cutoff) continue;
                File.Delete(file);
                removed++;
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            }
        }

        return removed;
    }

    internal static FileStream Create(string folder, DateTime start) {
        for (var attempt = 0; ; attempt++) {
            var path = Path.Combine(folder, FileName(start, attempt));
            try {
                return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 64 * 1024);
            } catch (IOException) when (attempt < 20 && File.Exists(path)) {
            }
        }
    }
}
