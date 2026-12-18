using System.Collections.Generic;
using System.Globalization;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace SSMP.Game.Client.Save;

internal static class DelayedSpawn {
    private const float CannonVolleySeconds = .05f;

    internal static bool IsRandom(FsmStateAction action) =>
        action is SpawnObjectFromGlobalPoolDelay {
            Enabled: true, delayMin: { IsNone: false } min, delayMax: { IsNone: false } max
        } && min.Value != max.Value;

    // All delayed actions enter together. Only the first needs a counter in the creature snapshot.
    internal static int Round(Dictionary<int, int> counts, int first, bool starts) {
        counts.TryGetValue(first, out var count);
        if (starts) {
            counts[first] = count + 1;
            return count;
        }

        return System.Math.Max(0, count - 1);
    }

    internal static float PairScore(string? scene, string name, float timeError, float dx, float tolerance) {
        if (scene == "Bay_Treasure_Island" && System.Math.Abs(dx) > tolerance &&
            name is "spawned Pirate Cannonball FlareDrop/" or
                "spawned Pirate Cannonball FlareDrop/Explosion/Lava_Rock_Explode0001/Hero Damager") {
            return timeError + CannonVolleySeconds;
        }

        return timeError;
    }

    internal static string PairKey(string? scene, string name, float originX) {
        if (scene != "Belltown_Shrine" ||
            name != "spawned Spinner_vertical_slash_long_new/blade/hero_damager") {
            return name;
        }

        // Both integer and half-unit columns exist. The animated blade is offset from its fixed spawn root.
        return name + " x=" + originX.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
