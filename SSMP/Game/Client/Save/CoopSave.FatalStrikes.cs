using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly ConditionalWeakTable<ClientPlayerData, Dictionary<HealthManager, uint>> _diedOfBlows = new();

    private bool TakeCreatureDeath(ClientPlayerData player, HealthManager health, CoopSaveUpdate update, out uint strike) {
        strike = update.Key == 0 && update.Amounts.Count > 0 ? unchecked((uint) update.Amounts[0]) : 0;
        if (strike != 0) {
            var strikes = _diedOfBlows.GetOrCreateValue(player);
            if (!strikes.TryGetValue(health, out var previous) || unchecked((int) (strike - previous)) > 0) {
                strikes[health] = strike;
            }
        }
        return OwnCreatures.TakeDeath(health.gameObject, update.Sequence);
    }

    private bool DiedOfBlow(HealthManager health, ushort striker, uint strike) {
        return strike != 0 && _playerData.TryGetValue(striker, out var player) &&
               _diedOfBlows.TryGetValue(player, out var strikes) && strikes.TryGetValue(health, out var fatal) &&
               unchecked((int) (strike - fatal)) <= 0;
    }
}
