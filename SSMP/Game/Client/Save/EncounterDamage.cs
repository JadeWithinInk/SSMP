namespace SSMP.Game.Client.Save;

internal static class EncounterDamage {
    internal static int Credited(int health, int resolvedLoss, bool? localStrike, bool localSource, bool remote) {
        if (remote || !(localStrike ?? localSource) || health <= 0 || resolvedLoss <= 0) {
            return 0;
        }

        return System.Math.Min(health, resolvedLoss);
    }
}
