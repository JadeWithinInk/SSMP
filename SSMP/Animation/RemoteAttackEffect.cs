using System;
using System.Collections.Generic;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Animation;

internal abstract class RemoteAttackEffect : AnimationEffect {
    /// <summary>
    /// The object layer for attacks.
    /// </summary>
    protected const int AttackLayer = (int) GlobalEnums.PhysLayers.HERO_ATTACK;

    /// <summary>
    /// Stores HP values before remote visual-only enemy hits so the hit pipeline can run without allowing remote attack
    /// replicas to directly apply PvE damage.
    /// </summary>
    private static readonly Dictionary<int, int> RemoteVisualHitHpBefore = new();

    /// <summary>
    /// Cached delegate to store enemy HP before applying remote visual-only damage.
    /// </summary>
    private static readonly Action<HealthManager, HitInstance> WillDamageEnemyOptionsDelegate =
        StoreHpBeforeRemoteVisualHit;

    /// <summary>
    /// Cached delegate to restore enemy HP after applying remote visual-only damage.
    /// </summary>
    private static readonly Action<HealthManager> DamagedEnemyHealthManagerDelegate = RestoreHpAfterRemoteVisualHit;

    static RemoteAttackEffect() {
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += (_, _) => RemoteVisualHitHpBefore.Clear();
    }

    /// <summary>
    /// Fixes a remote attack's components: marks the attack as a remote player's, so that GamePatcher can keep objects
    /// from knocking back the local player when a remote player hits them, and lets its <see cref="DamageEnemies"/>
    /// components play visual enemy hit reactions without directly applying PvE damage or lethal enemy side effects.
    /// </summary>
    /// <param name="target">The object that may contain one or more <see cref="DamageEnemies"/> components.</param>
    internal static void FixRemoteAttack(GameObject target) {
        foreach (var damage in target.GetComponentsInChildren<DamageHero>(true)) {
            UnityEngine.Object.DestroyImmediate(damage);
        }

        // Mark the attack as belonging to a remote player, so that GamePatcher can keep interactable objects from
        // knocking back the local player when a remote player hits them
        target.AddComponentIfNotPresent<RemoteAttackComponent>();

        var damageEnemiesComponents = target.GetComponentsInChildren<DamageEnemies>(true);

        foreach (var damageEnemies in damageEnemiesComponents) {
            damageEnemies.doesNotTink = true;
            damageEnemies.doesNotTinkThroughWalls = true;
            damageEnemies.doesNotParry = true;
            damageEnemies.silkGeneration = HitSilkGeneration.None;

            damageEnemies.nonLethal = true;
            damageEnemies.deathEndDamage = false;
            damageEnemies.deathEventTarget = null;
            damageEnemies.deathEvent = string.Empty;

            damageEnemies.WillDamageEnemyOptions -= WillDamageEnemyOptionsDelegate;
            damageEnemies.WillDamageEnemyOptions += WillDamageEnemyOptionsDelegate;

            damageEnemies.DamagedEnemyHealthManager -= DamagedEnemyHealthManagerDelegate;
            damageEnemies.DamagedEnemyHealthManager += DamagedEnemyHealthManagerDelegate;
        }
    }

    /// <summary>
    /// Stores the enemy HP before a remote visual-only hit applies damage.
    /// </summary>
    /// <param name="healthManager">The health manager that is about to be damaged.</param>
    /// <param name="hitInstance">The hit instance that is about to be applied.</param>
    private static void StoreHpBeforeRemoteVisualHit(HealthManager healthManager, HitInstance hitInstance) {
        RemoteVisualHitHpBefore[healthManager.GetInstanceID()] = healthManager.hp;
    }

    /// <summary>
    /// Restores enemy HP after a remote visual-only hit so visual reactions can play without applying PvE damage.
    /// </summary>
    /// <param name="healthManager">The health manager that was damaged by the remote visual-only hit.</param>
    private static void RestoreHpAfterRemoteVisualHit(HealthManager healthManager) {
        var instanceId = healthManager.GetInstanceID();
        if (!RemoteVisualHitHpBefore.Remove(instanceId, out var hpBeforeHit)) {
            return;
        }

        healthManager.hp = hpBeforeHit;
    }
}
