using SSMP.Networking.Packet.Data;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopHits {
    private GameObject? FigureOfThrowTarget(ushort code, ushort thrower, ushort recipient) {
        switch (code) {
            case ThrownThings.NoPlayer:
                return null;
            case ThrownThings.ThrowersPlayer:
                return FigureOf(thrower);
        }

        if (recipient != CoopTargets.Everyone && code != recipient || _playerData.ContainsKey(code)) {
            return FigureOf(code);
        }

        var hero = HeroController.SilentInstance;
        return hero != null ? hero.gameObject : null;
    }
}
