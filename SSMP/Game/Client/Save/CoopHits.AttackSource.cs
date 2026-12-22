using System;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopHits {
    internal Action<DamageEnemies, GameObject>? TrackNail { private get; set; }

    private bool OnDoDamage(
        Func<DamageEnemies, GameObject, bool, bool> orig,
        DamageEnemies self,
        GameObject target,
        bool isFirstHit
    ) {
        var hero = HeroController.instance;
        if (hero == null) {
            return orig(self, target, isFirstHit);
        }

        if (RemoteAttackComponent.IsRemoteAttack(self.gameObject)) {
            return DoRemoteDamage(orig, self, target, isFirstHit, hero);
        }

        TrackNail?.Invoke(self, target);
        if (self.started || self.sourceIsHero || !self.transform.IsChildOf(hero.transform)) {
            return orig(self, target, isFirstHit);
        }

        self.sourceIsHero = true;
        try {
            return orig(self, target, isFirstHit);
        } finally {
            if (!self.started) {
                self.sourceIsHero = false;
            }
        }
    }
}
