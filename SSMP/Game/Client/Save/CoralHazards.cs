using System;
using SSMP.Util;

namespace SSMP.Game.Client.Save;

internal static class CoralHazards {
    internal enum Roll { ZapX, ZapY, Delay, Rotation }

    internal const string Nest = "Coral_29";
    internal const string Tower = "Memory_Coral_Tower";

    internal static bool IsSpear(string path) {
        var parts = path.Split('/');
        if (!(parts.Length == 3 && parts[0] == "Boss Scene" && parts[1] == "Entry Spears") &&
            !(parts.Length == 4 && parts[0] == "Battle Scenes" &&
              parts[1].StartsWith("Battle Scene Chamber ", StringComparison.Ordinal) &&
              (parts[2].StartsWith("Wave ", StringComparison.Ordinal) ||
               parts[2].StartsWith("End Spikes ", StringComparison.Ordinal)))) {
            return false;
        }

        var name = parts[parts.Length - 1];
        return Numbered(name, "Coral_spear_spawner") || Numbered(name, "Coral_spear_spawner persistent");
    }

    internal static bool IsZap(string path) {
        var parts = path.Split('/');
        return parts.Length == 4 && parts[0] == "Boss Scene" && parts[1] == "Zap Clusters" &&
               parts[2].StartsWith("Cluster ", StringComparison.Ordinal) && Numbered(parts[3], "Mega Jelly Zap");
    }

    private static bool Numbered(string name, string stem) {
        if (name == stem) {
            return true;
        }

        return name.StartsWith(stem + " (", StringComparison.Ordinal) && name.EndsWith(")", StringComparison.Ordinal) &&
               int.TryParse(name.Substring(stem.Length + 2, name.Length - stem.Length - 3), out _);
    }

    internal static int Seed(string path, int visit, Roll roll, int attack = 0) {
        var hash = StableHash.Add(StableHash.Of(path), (uint) visit);
        return unchecked((int) StableHash.Add(StableHash.Add(hash, (uint) roll), (uint) attack));
    }

    internal static float RotationDelta(float initial, float current, float offset) => initial - current + offset;
}
