using GlobalEnums;
using SSMP.Game.Client.Entity;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private static HealthManager? MeleeEnemy(DamageHero attack) =>
        attack != null && attack.canClashTink ? AttachedEnemy(attack) : null;

    internal static HealthManager? AttachedEnemy(DamageHero attack) {
        if (attack == null || attack.hazardType != HazardType.ENEMY || ThrownThings.IsThrown(attack.gameObject)) return null;
        var part = attack.GetComponentInParent<HealthManager>(true);
        if (part == null || part.gameObject == attack.gameObject) return null;
        for (var node = attack.transform; node != part.transform; node = node.parent) {
            if (node == null || node.gameObject.layer == (int) PhysLayers.PROJECTILES ||
                node.TryGetComponent<FireballProjectile>(out _))
                return null;
        }
        var owner = OwnCreatures.OwningHealth(part);
        var enemy = owner != null && owner.TryGetComponent<HealthManager>(out var main)
            ? main : part.sendDamageTo != null ? part.sendDamageTo : part;
        return enemy != null && enemy.isActiveAndEnabled && !enemy.isDead && enemy.hp > 0 &&
            !OwnCreatures.FightsCreatures(enemy.gameObject) && !PersonalPlaces.Contains(enemy.gameObject) ? enemy : null;
    }
}
