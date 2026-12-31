using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using Newtonsoft.Json;

namespace SSMP.Logging;

internal static class BugReportArchive {
    private const long MaxUnpacked = 256L * 1024 * 1024;
    private const int ChunkSize = 64 * 1024;

    internal static HttpContent Gist(string id, string[] logs, CancellationToken token, int limit = 8 * 1024 * 1024) {
        if (logs.Length is < 1 or > 3 || logs.Select(Path.GetFileName).Distinct().Count() != logs.Length)
            throw new IOException();
        var utf8 = new UTF8Encoding(false, true);
        var buffer = new byte[limit];
        using var stream = new MemoryStream(buffer);
        var remaining = limit;
        string Read(string path) {
            token.ThrowIfCancellationRequested();
            if (!SessionLogFiles.IsSession(path, out _, out _)) throw new IOException();
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = file.Length;
            if (length > remaining) throw new InvalidDataException();
            remaining -= (int) length;
            var bytes = new byte[length];
            for (var offset = 0; offset < bytes.Length;) {
                token.ThrowIfCancellationRequested();
                var count = file.Read(bytes, offset, System.Math.Min(ChunkSize, bytes.Length - offset));
                if (count == 0) throw new EndOfStreamException();
                offset += count;
            }
            var text = utf8.GetString(bytes);
            if (string.IsNullOrWhiteSpace(text) || text.Contains('\0')) throw new IOException();
            return text;
        }

        try {
            using var writer = new StreamWriter(stream, utf8, ChunkSize, true);
            var files = logs.Select(path => new { name = Path.GetFileName(path), content = Read(path) });
            new JsonSerializer().Serialize(writer, new { id, consent = true, files });
        } catch (NotSupportedException ex) {
            throw new InvalidDataException("Gist request exceeds size limit.", ex);
        }
        token.ThrowIfCancellationRequested();
        var content = new ByteArrayContent(buffer, 0, (int) stream.Position);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return content;
    }

    internal static (string? Path, int Count) ExportZip(string folder, string[] logs, CancellationToken token,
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
        var buffer = new byte[ChunkSize];
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true)) {
            for (var i = 0; i < snapshots.Count; i++) {
                var (source, length) = snapshots[i];
                if (length > remaining) return i;
                remaining -= length;
                source.Position = 0;
                using (var target = archive.CreateEntry(Path.GetFileName(source.Name)).Open()) {
                    while (length > 0) {
                        token.ThrowIfCancellationRequested();
                        int count;
                        try {
                            count = source.Read(buffer, 0, (int) System.Math.Min(length, buffer.Length));
                        } catch (IOException) {
                            return i;
                        }
                        if (count == 0) return i;
                        target.Write(buffer, 0, count);
                        length -= count;
                        if (output.Position > maxBytes) return i;
                    }
                }
                if (output.Length > maxBytes) return i;
            }
        }
        return output.Length <= maxBytes ? -1 : snapshots.Count - 1;
    }
}
