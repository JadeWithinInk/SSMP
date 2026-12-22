using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly ConditionalWeakTable<ClientPlayerData, Dictionary<HealthManager, uint>> _diedOfBlows = new();

    internal static bool RepeatsSpecialDeath(HealthManager health, HealthManager? emptyBeforeReplay, bool forced) =>
        ReferenceEquals(health, emptyBeforeReplay) && !forced && health.hasSpecialDeath && health.hp <= 0 &&
        OwnCreatures.IsMarkedDead(health.gameObject);

    internal static bool ClearsBlowWait(HealthManager health, ulong number) =>
        !OwnCreatures.HasPlayedDeath(health.gameObject, number) ||
        OwnCreatures.DeathsOf(health.gameObject) == number && OwnCreatures.IsMarkedDead(health.gameObject);

    private bool TakeCreatureDeath(ClientPlayerData player, HealthManager health, CoopSaveUpdate update, out uint strike) {
        strike = RememberFatalStrike(player, health, update);
        if (OwnLosses.IsEarlierLife(health, update.Sequence) ||
            !OwnCreatures.TakeDeath(health.gameObject, update.Sequence)) return false;
        PrepareDeathPose(player, health, update);
        // Clear health before the first death step can mistake the old HP for a revival.
        OwnLosses.ApplyDeath(health, update.Sequence);
        return true;
    }

    private static uint FatalStrike(CoopSaveUpdate update) =>
        update.Key == 0 && update.Amounts is { Count: > 0 } ? unchecked((uint) update.Amounts[0]) : 0;

    private uint RememberFatalStrike(ClientPlayerData player, HealthManager health, CoopSaveUpdate update) {
        var strike = FatalStrike(update);
        if (strike != 0) {
            var strikes = _diedOfBlows.GetOrCreateValue(player);
            if (!strikes.TryGetValue(health, out var previous) || unchecked((int) (strike - previous)) > 0) {
                strikes[health] = strike;
            }
        }
        return strike;
    }

    private bool DiedOfBlow(HealthManager? health, ClientPlayerData player, CoopHitUpdate hit) {
        var strike = hit.Strike;
        if (strike == 0 || hit.FromSceneHost) return false;
        if (_summonWords.Count > 0 && HasQueuedFatalStrike(player, strike, (hit.Scene, hit.Path))) return true;
        if (health == null) return false;
        _diedOfBlows.TryGetValue(player, out var strikes);
        if (strikes != null && strikes.TryGetValue(health, out var fatal) && unchecked((int) (strike - fatal)) <= 0) {
            return true;
        }
        var target = OwnLosses.DamageTarget(health, hit.ExtraDamage);
        if (target == health) return false;
        if (strikes != null && strikes.TryGetValue(target, out var forwarded) && forwarded == strike) return true;
        return _summonWords.Count > 0 && OwnCreatures.PathOf(target.gameObject) is { } at &&
               HasQueuedFatalStrike(player, strike, at);
    }
}
