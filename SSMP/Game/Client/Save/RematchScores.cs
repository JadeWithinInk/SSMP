using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SSMP.Game.Client.Save;

internal static class RematchScores {
    internal static long Record(string directory, RematchPlan plan, IEnumerable<string> members, long elapsedMs, bool won) {
        var team = members.OrderBy(key => key, StringComparer.Ordinal).ToArray();
        if (!plan.Valid || elapsedMs <= 0 || team.Length < 2 || team.Any(string.IsNullOrWhiteSpace) ||
            team.Distinct(StringComparer.Ordinal).Count() != team.Length) {
            throw new InvalidDataException("Invalid rematch result.");
        }

        var key = Digest(JsonConvert.SerializeObject(new { plan.Mode, plan.Bosses, plan.Health, plan.Damage, team }));
        var path = Path.Combine(directory, key + ".json");
        var exists = File.Exists(path);
        var best = exists ? ReadBest(path, key) : 0;
        if (won && (best == 0 || elapsedMs < best)) {
            best = elapsedMs;
        }
        var score = new JObject {
            ["version"] = 1,
            ["won"] = won,
            ["elapsedMs"] = elapsedMs,
            ["bestMs"] = best
        };
        score["checksum"] = Digest(key + score.ToString(Formatting.None));
        var bytes = Encoding.UTF8.GetBytes(score.ToString(Formatting.None));
        Directory.CreateDirectory(directory);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                file.Write(bytes, 0, bytes.Length);
                file.Flush(true);
            }
            if (exists) {
                File.Replace(temp, path, null);
            } else {
                File.Move(temp, path);
            }
        } finally {
            File.Delete(temp);
        }
        return best;
    }

    private static long ReadBest(string path, string key) {
        if (new FileInfo(path).Length is 0 or > 4096) {
            throw new InvalidDataException("Invalid rematch score size.");
        }
        try {
            var score = JObject.Parse(File.ReadAllText(path));
            var checksum = (string?) score["checksum"];
            score.Remove("checksum");
            if (checksum != Digest(key + score.ToString(Formatting.None)) || (int?) score["version"] != 1 ||
                (long?) score["elapsedMs"] is not { } elapsed || elapsed <= 0 ||
                (long?) score["bestMs"] is not { } best || best < 0 ||
                (bool?) score["won"] is not { } won || won && (best == 0 || best > elapsed)) {
                throw new InvalidDataException("Invalid rematch score.");
            }
            return best;
        } catch (Exception ex) when (ex is JsonException or FormatException or OverflowException or ArgumentException) {
            throw new InvalidDataException("Unreadable rematch score.", ex);
        }
    }

    private static string Digest(string value) {
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
    }
}
