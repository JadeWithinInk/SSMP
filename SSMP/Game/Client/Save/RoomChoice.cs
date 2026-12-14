using System;
using System.Collections.Generic;

namespace SSMP.Game.Client.Save;

internal static class RoomChoice {
    internal static bool Outside(float x, float y, float padX, float padY) =>
        x <= -padX || x >= 1f + padX || y <= -padY || y >= 1f + padY;

    // Negative keys keep the two groups of four vine slots separate from the boss's own action indices.
    internal static int VineSlot(string state, int index) => index is >= 0 and < 4
        ? state switch {
            "Grow Front" => -1 - index,
            "Grow Back" => -5 - index,
            _ => 0
        }
        : 0;

    internal static Dictionary<int, T?> Plan<T>(List<T> available, Random dice) where T : class {
        var order = new List<T>(8);
        while (order.Count < 8 && available.Count > 0) {
            var index = dice.Next(available.Count);
            order.Add(available[index]);
            available.RemoveAt(index);
        }

        // Either row can stop at the arena boundary. Draw from opposite ends so a skipped row wastes no vines.
        var plan = new Dictionary<int, T?>(8);
        for (var i = 0; i < 4; i++) {
            plan[VineSlot("Grow Front", i)] = i < order.Count ? order[i] : null;
            plan[VineSlot("Grow Back", i)] = i < order.Count ? order[order.Count - 1 - i] : null;
        }

        return plan;
    }

    internal static bool Reserve<T>(List<T> available, HashSet<T> spawned, T selected) where T : class {
        if (spawned.Contains(selected) || !available.Remove(selected)) {
            return false;
        }

        spawned.Add(selected);
        return true;
    }
}
