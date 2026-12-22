using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly ConditionalWeakTable<ClientPlayerData, Dictionary<HealthManager, uint>> _diedOfBlows = new();

    private bool TakeCreatureDeath(ClientPlayerData player, HealthManager health, CoopSaveUpdate update, out uint strike) {
        strike = RememberFatalStrike(player, health, update);
        return OwnCreatures.TakeDeath(health.gameObject, update.Sequence);
    }

    private uint RememberFatalStrike(ClientPlayerData player, HealthManager health, CoopSaveUpdate update) {
        var strike = update.Key == 0 && update.Amounts is { Count: > 0 } ? unchecked((uint) update.Amounts[0]) : 0;
        if (strike != 0) {
            var strikes = _diedOfBlows.GetOrCreateValue(player);
            if (!strikes.TryGetValue(health, out var previous) || unchecked((int) (strike - previous)) > 0) {
                strikes[health] = strike;
            }
        }
        return strike;
    }

    private bool DiedOfBlow(HealthManager health, ClientPlayerData player, uint strike, bool extra) {
        if (strike == 0 || !_diedOfBlows.TryGetValue(player, out var strikes)) return false;
        if (strikes.TryGetValue(health, out var fatal) && unchecked((int) (strike - fatal)) <= 0) return true;
        var target = OwnLosses.DamageTarget(health, extra);
        return target != health && strikes.TryGetValue(target, out var forwarded) && forwarded == strike;
    }
}
