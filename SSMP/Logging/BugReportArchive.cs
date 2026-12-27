using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SSMP.Logging;

internal static class BugReportArchive {
    private const long MaxUnpacked = 256L * 1024 * 1024;
    private const int ChunkSize = 64 * 1024;
    private const string Hidden = "[redacted]";
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private static readonly Regex Identity = Pattern(
        @"(?:username\s*[:=]\s*|Starting a check with |Turned down a hello from |Sent world progress to |Player ')" +
        @"(?<name>[^:'\r\n]{1,64})(?=:|'\s|\r?$)");
    private static readonly Regex Email = Pattern(@"[\w.%+-]{1,64}@[\w.-]+\.\w+");
    private static readonly Regex Private = Pattern(
        @"\b(?:(?:chat(?:box|message)?|auth(?:orization)?|cookie|password|passwd|passphrase|bearer|secret|user[ _-]?name|nickname|email|" +
        @"(?:(?:auth|authentication|access|refresh|api|host|join|save|player|session|secret)[ _-]?)?(?:token|key)|" +
        @"(?:lobby|room|invite|steam|session|player|user)[ _-]?(?:code|id)|starting a check with|turned down a hello from)\b.*" +
        @"|(?:lobby|room|user)[""']?\s*[:=].*|lobby\s+['""]?[a-z\d]{4,}\b.*|(?:https?|wss?)://[^\s]+" +
        @"|(?:github_pat_|gh[pousr]_|sk-)[\w-]+|(?:\d{16,20}|[a-f\d]{32,}|[a-f\d]{8}(?:-[a-f\d]{4}){3}-[a-f\d]{12})\b" +
        @"|(?:\d{1,3}\.){3}\d{1,3}(?::\d+)?|(?:[a-f\d]{1,4}:){7}[a-f\d]{1,4})" +
        @"|(?:[a-z]:[\\/]|\\\\|/(?:home|users|root|mnt|var|tmp)/).*|\(\d{1,5}, [^\d+-][^)]{0,64}\)");
    private static readonly Regex ShortIPv6 = Pattern(@"(?:[a-f\d]{1,4}:){0,6}[a-f\d]{0,4}::[a-f\d:%.]*");

    private static Regex Pattern(string expression) => new(expression,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    internal static (string? Path, int Count) Create(string folder, string[] logs, CancellationToken token,
        long maxBytes = 24_000_000) {
        token.ThrowIfCancellationRequested();
        if (logs.Length == 0) return (null, 0);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(Path.GetFullPath(folder), $"SSMP-logs-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip");
        var temp = path + ".partial";
        var snapshots = new List<(FileStream File, long Length)>();
        try {
            foreach (var log in logs.Distinct().Take(3)) {
                if (!SessionLogFiles.IsSession(log, out _, out _)) continue;
                try {
                    FileStream? file = new(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    try {
                        var length = file.Length;
                        if (length > 0 && length <= MaxUnpacked) {
                            snapshots.Add((file, length));
                            file = null;
                        }
                    } finally {
                        file?.Dispose();
                    }
                } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                }
            }

            while (snapshots.Count > 0) {
                var skipped = WriteArchive(temp, snapshots, token, maxBytes);
                token.ThrowIfCancellationRequested();
                if (skipped < 0) {
                    File.Move(temp, path);
                    return (path, snapshots.Count);
                }
                snapshots[skipped].File.Dispose();
                snapshots.RemoveAt(skipped);
            }
            return (null, 0);
        } finally {
            foreach (var snapshot in snapshots) snapshot.File.Dispose();
            File.Delete(temp);
        }
    }

    private static int WriteArchive(string path, List<(FileStream File, long Length)> snapshots,
        CancellationToken token, long maxBytes) {
        using var output = new FileStream(path, FileMode.Create, FileAccess.Write);
        var remaining = MaxUnpacked;
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true)) {
            for (var i = 0; i < snapshots.Count; i++) {
                var (source, length) = snapshots[i];
                source.Position = 0;
                using (var target = archive.CreateEntry(Path.GetFileName(source.Name)).Open()) {
                    if (!WriteLog(source, length, target, output, maxBytes, ref remaining, token)) return i;
                }
                if (output.Length > maxBytes) return i;
            }
        }
        return output.Length <= maxBytes ? -1 : snapshots.Count - 1;
    }

    private static bool WriteLog(FileStream source, long length, Stream target, Stream zip, long maxBytes,
        ref long remaining, CancellationToken token) {
        var buffer = new byte[ChunkSize];
        var line = new byte[ChunkSize];
        var used = 0;
        var filter = new Redactor();
        while (length > 0) {
            token.ThrowIfCancellationRequested();
            int count;
            try {
                count = source.Read(buffer, 0, (int) System.Math.Min(length, buffer.Length));
            } catch (IOException) {
                return false;
            }
            if (count == 0) return false;
            length -= count;
            for (var pos = 0; pos < count;) {
                var end = Array.IndexOf(buffer, (byte) '\n', pos, count - pos);
                var size = (end < 0 ? count : end) - pos;
                if (used + size <= line.Length) Buffer.BlockCopy(buffer, pos, line, used, size);
                used += size;
                pos += size;
                if (end < 0 && length > 0) break;
                var text = used > line.Length ? Hidden : filter.Apply(Utf8.GetString(line, 0, used));
                var bytes = Utf8.GetBytes(end >= 0 ? text + "\n" : text);
                remaining -= bytes.Length;
                if (remaining < 0) return false;
                target.Write(bytes, 0, bytes.Length);
                used = 0;
                pos++;
            }
            if (zip.Position > maxBytes) return false;
        }
        return true;
    }

    private sealed class Redactor {
        private readonly HashSet<string> _names = new();
        private Regex? _players;

        internal string Apply(string line) {
            if (line.Contains('\0')) return Hidden;
            try {
                var match = Identity.Match(line);
                if (match.Success && _names.Count < 32 && _names.Add(match.Groups["name"].Value)) {
                    _players = Pattern(@"(?<!\w)(?:" + string.Join("|", _names.Select(Regex.Escape)) + @")(?!\w)");
                }
                if (line.Contains('@')) line = Email.Replace(line, Hidden);
                if (line.Contains("::")) line = ShortIPv6.Replace(line, Hidden);
                line = Private.Replace(line, Hidden);
                return _players?.Replace(line, Hidden) ?? line;
            } catch (RegexMatchTimeoutException) {
                return Hidden;
            }
        }
    }
}
