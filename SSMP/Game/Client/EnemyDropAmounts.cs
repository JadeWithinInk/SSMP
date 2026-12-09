using SSMP.Game.Settings;

namespace SSMP.Game.Client;

internal static class EnemyDropAmounts {
    internal static int ScaleCount(int count, EnemyDropMultiplier multiplier) {
        if (count <= 0) return count;

        return multiplier switch {
            EnemyDropMultiplier.OneAndAHalf => Add(count, (count + 1L) / 2),
            EnemyDropMultiplier.Double => Add(count, count),
            _ => count
        };
    }

    internal static (int Small, int Medium, int Large, int Smooth) ScaleRosaries(
        (int Small, int Medium, int Large, int Smooth) counts,
        EnemyDropMultiplier multiplier,
        int smallValue, int mediumValue, int largeValue
    ) {
        var (small, medium, large, smooth) = counts;
        if (multiplier == EnemyDropMultiplier.Double) {
            return (ScaleCount(small, multiplier), ScaleCount(medium, multiplier),
                ScaleCount(large, multiplier), ScaleCount(smooth, multiplier));
        }

        if (multiplier != EnemyDropMultiplier.OneAndAHalf || smallValue <= 0 || mediumValue <= 0 || largeValue <= 0 ||
            small < 0 || medium < 0 || large < 0 || smooth < 0) return counts;

        var oddValue = (small % 2) * (long) smallValue + (medium % 2) * (long) mediumValue +
                       (large % 2 + smooth % 2) * (long) largeValue;
        var remainder = (oddValue + 1) / 2;
        var extraMedium = remainder / mediumValue;
        var extraSmall = (remainder % mediumValue + smallValue / 2) / smallValue;
        return (Add(small, small / 2 + extraSmall), Add(medium, medium / 2 + extraMedium),
            Add(large, large / 2), Add(smooth, smooth / 2));
    }

    private static int Add(int count, long extra) {
        const int maxFlingCount = int.MaxValue - 1;
        if (count >= maxFlingCount) return count;
        return (int) System.Math.Min(count + extra, maxFlingCount);
    }
}
