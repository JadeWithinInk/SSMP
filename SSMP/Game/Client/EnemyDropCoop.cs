using System;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using SSMP.Api.Server;
using SSMP.Game.Settings;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client;

internal sealed class EnemyDropCoop(Func<IServerSettings?> roomSettings) {
    private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [ThreadStatic]
    private static (HealthManager? Enemy, EnemyDropMultiplier Rosaries, EnemyDropMultiplier Shards) _currentDrop;

    private Hook? _spawnHook;
    private ILHook? _captureHook;
    private bool _capturesDrop;
    internal Func<bool>? SuppressRewards { get; set; }
    internal bool RewardsGuarded => _capturesDrop && _spawnHook != null && _captureHook != null && SuppressRewards != null;

    private delegate void SpawnCurrency(
        HealthManager enemy, Transform spawnPoint, float speedMin, float speedMax, float angleMin, float angleMax,
        int small, int medium, int large, int smooth, bool geoFlash, int shards, bool shardsFlash
    );

    private delegate void SpawnCurrencyDetour(
        SpawnCurrency orig, HealthManager enemy, Transform spawnPoint,
        float speedMin, float speedMax, float angleMin, float angleMax,
        int small, int medium, int large, int smooth, bool geoFlash, int shards, bool shardsFlash
    );

    internal void RegisterHooks() {
        var die = typeof(HealthManager).GetMethod(nameof(HealthManager.Die), InstanceFlags, null,
            [typeof(float?), typeof(AttackTypes), typeof(NailElements), typeof(GameObject), typeof(bool), typeof(float),
                typeof(bool), typeof(bool)], null);
        var spawn = typeof(HealthManager).GetMethod("SpawnCurrency", InstanceFlags, null,
            [typeof(Transform), typeof(float), typeof(float), typeof(float), typeof(float), typeof(int), typeof(int),
                typeof(int), typeof(int), typeof(bool), typeof(int), typeof(bool)], null);
        if (die == null || spawn == null) {
            Logger.Warn("Could not find the enemy currency drop methods; room drop multipliers are unavailable.");
            return;
        }

        try {
            _spawnHook = new Hook(spawn, new SpawnCurrencyDetour(OnSpawnCurrency));
            _captureHook = new ILHook(die, CaptureDropMultipliers);
        } catch (Exception exception) {
            DeregisterHooks();
            Logger.Error($"Could not enable room drop multipliers: {exception}");
        }
    }

    internal void DeregisterHooks() {
        _capturesDrop = false;
        _captureHook?.Dispose();
        _captureHook = null;
        _spawnHook?.Dispose();
        _spawnHook = null;
    }

    private void CaptureDropMultipliers(ILContext il) {
        _capturesDrop = false;
        var cursor = new ILCursor(il);
        if (!cursor.TryGotoNext(MoveType.After,
                instruction => instruction.OpCode == OpCodes.Ldftn &&
                               instruction.Operand is MethodReference { Name: var name } &&
                               name.StartsWith("<Die>", StringComparison.Ordinal),
                instruction => instruction.MatchNewobj(typeof(Action<Transform>)))) {
            Logger.Warn("Could not find the enemy death drop callback; room drop multipliers are unavailable.");
            return;
        }

        // A corpse can run this callback later, after the host has changed the room options.
        cursor.Emit(OpCodes.Ldarg_0);
        cursor.EmitDelegate<Func<Action<Transform>, HealthManager, Action<Transform>>>(WithDropMultipliers);
        _capturesDrop = true;
    }

    private Action<Transform> WithDropMultipliers(Action<Transform> spawn, HealthManager enemy) {
        if (SuppressRewards?.Invoke() == true) return static _ => { };
        var settings = roomSettings();
        var rosaries = (EnemyDropMultiplier) (settings?.EnemyRosaryDropMultiplier ?? 0);
        var shards = (EnemyDropMultiplier) (settings?.EnemyShellShardDropMultiplier ?? 0);
        if (rosaries == EnemyDropMultiplier.Original && shards == EnemyDropMultiplier.Original) return spawn;

        return point => {
            var previous = _currentDrop;
            _currentDrop = (enemy, rosaries, shards);
            try {
                spawn(point);
            } finally {
                _currentDrop = previous;
            }
        };
    }

    private void OnSpawnCurrency(
        SpawnCurrency orig, HealthManager enemy, Transform spawnPoint,
        float speedMin, float speedMax, float angleMin, float angleMax,
        int small, int medium, int large, int smooth, bool geoFlash, int shards, bool shardsFlash
    ) {
        if (SuppressRewards?.Invoke() == true) return;
        var active = _currentDrop;
        if (ReferenceEquals(active.Enemy, enemy) && !geoFlash && !shardsFlash) {
            if (active.Rosaries != EnemyDropMultiplier.Original && (small | medium | large | smooth) != 0) {
                (small, medium, large, smooth) = EnemyDropAmounts.ScaleRosaries((small, medium, large, smooth),
                    active.Rosaries, GlobalSettings.Gameplay.SmallGeoValue.Value,
                    GlobalSettings.Gameplay.MediumGeoValue.Value, GlobalSettings.Gameplay.LargeGeoValue.Value);
            }
            shards = EnemyDropAmounts.ScaleCount(shards, active.Shards);
        }

        orig(enemy, spawnPoint, speedMin, speedMax, angleMin, angleMax,
            small, medium, large, smooth, geoFlash, shards, shardsFlash);
    }
}
