extern alias production;

using production::SSMP.Game.Client.Save;
using Roll = production::SSMP.Game.Client.Save.CoralHazards.Roll;

namespace ProtocolCheck;

internal static class CoralHazardCheck {
    internal static void Run() {
        const string zap = "Boss Scene/Zap Clusters/Cluster 2/Mega Jelly Zap (6)";
        const string sibling = "Boss Scene/Zap Clusters/Cluster 2/Mega Jelly Zap";
        const string spear = "Battle Scenes/Battle Scene Chamber 3/Wave 4d - bubbler intro/Coral_spear_spawner (3)";
        const string persistent = "Battle Scenes/Battle Scene Chamber 4/End Spikes A/Coral_spear_spawner persistent";
        const string entry = "Boss Scene/Entry Spears/Coral_spear_spawner (1)";
        Require(CoralHazards.IsZap(zap) && CoralHazards.IsZap(sibling) &&
            !CoralHazards.IsZap("Boss Scene/Mega Jelly Zap") && !CoralHazards.IsZap(zap + "/Mega Jelly Zap"),
            "Only the cluster's own zap children share a position.");
        Require(CoralHazards.IsSpear(spear) && CoralHazards.IsSpear(persistent) && CoralHazards.IsSpear(entry) &&
            !CoralHazards.IsSpear(spear + "/Coral_spear_spawner") && !CoralHazards.IsSpear(entry + "(Clone)") &&
            !CoralHazards.IsSpear("Other/Coral_spear_spawner"), "Do not randomize the blade or unrelated objects.");

        var x = CoralHazards.Seed(zap, 3, Roll.ZapX, 17);
        var y = CoralHazards.Seed(zap, 3, Roll.ZapY, 17);
        var other = CoralHazards.Seed(sibling, 3, Roll.ZapX, 17);
        Require(x != y && x != other && x != CoralHazards.Seed(zap, 3, Roll.ZapX, 18),
            "Axes, children and subsequent attacks must have separate rolls.");
        var snapshot = FsmRollCounts.Decode([42, 17]);
        Require(CoralHazards.Seed(zap, 3, Roll.ZapY, snapshot[42]) == y &&
            CoralHazards.Seed(zap, 3, Roll.ZapX, snapshot[42]) == x,
            "A joining client can recover the current zap without activating its siblings first.");

        var delay = CoralHazards.Seed(spear, 4, Roll.Delay);
        Require(delay != CoralHazards.Seed(spear, 4, Roll.Rotation) &&
            delay != CoralHazards.Seed(persistent, 4, Roll.Delay) && delay != CoralHazards.Seed(spear, 5, Roll.Delay),
            "Spear rolls are independent by wave path, purpose and room visit.");
        var angle = 359f;
        foreach (var current in new[] { angle, 1f, 1f }) {
            Require((current + CoralHazards.RotationDelta(angle, current, 2f)) % 360f == 1f,
                "A relative rotation must not accumulate after a spear is reactivated.");
        }
        Console.WriteLine("Coral hazards passed: cluster rolls, re-entry, spear scope and repeat activation.");
    }

    private static void Require(bool ok, string message) {
        if (!ok) {
            throw new InvalidOperationException(message);
        }
    }
}
