extern alias production;

using production::SSMP.Game.Client;
using production::SSMP.Game.Settings;

namespace ProtocolCheck;

internal static class EnemyDropAmountsCheck {
    public static void Run() {
        const int smallValue = 1;
        const int mediumValue = 5;
        const int largeValue = 15;

        foreach (var multiplier in Enum.GetValues<EnemyDropMultiplier>()) {
            for (var count = 0; count <= 128; count++) {
                Require(EnemyDropAmounts.ScaleCount(count, multiplier) == Expected(count, multiplier),
                    $"Shard amount {count} is wrong at {multiplier}.");
            }

            for (var small = 0; small < 5; small++) {
                for (var medium = 0; medium < 5; medium++) {
                    for (var large = 0; large < 5; large++) {
                        for (var smooth = 0; smooth < 5; smooth++) {
                            var counts = (small, medium, large, smooth);
                            var result = EnemyDropAmounts.ScaleRosaries(counts, multiplier,
                                smallValue, mediumValue, largeValue);
                            var value = Total(counts);
                            Require(Total(result) == Expected(value, multiplier),
                                $"Rosary amount {counts} is wrong at {multiplier}: {result}.");
                            Require(result.Small >= small && result.Medium >= medium &&
                                    result.Large >= large && result.Smooth >= smooth,
                                "The extra rosaries must preserve every originally spawned rosary.");
                        }
                    }
                }
            }
        }

        Require(EnemyDropAmounts.ScaleCount(3, (EnemyDropMultiplier) byte.MaxValue) == 3,
            "An unknown shard multiplier must leave the amount alone.");
        Require(EnemyDropAmounts.ScaleRosaries((1, 2, 3, 4), (EnemyDropMultiplier) byte.MaxValue,
            smallValue, mediumValue, largeValue) == (1, 2, 3, 4),
            "An unknown rosary multiplier must leave all four counts alone.");
        Require(EnemyDropAmounts.ScaleCount(int.MaxValue - 2, EnemyDropMultiplier.Double) == int.MaxValue - 1,
            "A very large count must leave room for the game's exclusive upper bound.");
        Console.WriteLine("Enemy drop amounts passed: original, ×1.5, ×2, zero and mixed denominations.");

        static int Total((int Small, int Medium, int Large, int Smooth) counts) =>
            counts.Small * smallValue + counts.Medium * mediumValue + (counts.Large + counts.Smooth) * largeValue;
    }

    private static int Expected(int count, EnemyDropMultiplier multiplier) => multiplier switch {
        EnemyDropMultiplier.OneAndAHalf => (int) System.Math.Ceiling(count * 1.5),
        EnemyDropMultiplier.Double => count * 2,
        _ => count
    };

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
