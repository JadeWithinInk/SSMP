using System;
using System.Collections.Generic;
using GlobalEnums;
using SSMP.Networking.Packet.Data;
using SSMP.Ui;
using SSMP.Util;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SSMP.Game.Client;

internal static class EncounterDps {
    private static EncounterRound? _current;
    private static ulong _serial;
    private static bool _finishing;
    private static int _scene;
    internal static Func<bool>? Paused { get; set; }
    internal static Func<string, string, ulong, EncounterRound?>? CreateRound { get; set; }
    internal static EncounterRound? Current => _current;
    internal static bool Active => _current is { Running: true };
    internal static float Opacity => _current?.Opacity ?? 0f;
    internal static IReadOnlyList<(string Name, double Dps, bool Local)> Rows =>
        _current?.Rows ?? Array.Empty<(string, double, bool)>();

    internal static void Begin(string id) {
        var scene = SceneManager.GetActiveScene();
        if (Active && _scene == scene.handle) {
            _current!.Promote(id);
            return;
        }

        if (SceneUtil.IsNonGameplayScene(scene.name)) return;
        _scene = scene.handle;
        _finishing = false;
        _current = CreateRound?.Invoke(scene.name, id, ++_serial);
    }

    internal static void Record(int amount) {
        if (Active && Playing()) _current!.Record(amount);
    }

    private static bool Playing() =>
        Paused?.Invoke() != true &&
        global::GameManager.SilentInstance is { profileID: > 0, IsInSceneTransition: false } game &&
        game.GameState is GameState.PLAYING or GameState.PAUSED &&
        GameCameras.SilentInstance is { IsInCinematic: false };

    internal static void Finish(string id) {
        if (Active && _current!.Id == id) _finishing = true;
    }

    internal static void FinishBoss() {
        if (_current is { Running: true, Arena: false }) {
            _finishing = true;
        }
    }

    internal static void FinishTitle(HealthManager defeated) {
        if (_current is not { Running: true, Id: EncounterRound.Title } || defeated == null ||
            !EnemyHealthBars.IsBoss(defeated)) return;
        foreach (var other in HealthManager.EnumerateActiveEnemies()) {
            if (other != null && other != defeated && !other.isDead && other.hp > 0 && EnemyHealthBars.IsBoss(other)) {
                return;
            }
        }

        _finishing = true;
    }

    internal static void Cancel(string id) {
        if (_current?.Id == id && !_finishing && Active) Reset();
    }

    internal static void Reset() {
        _current = null;
        _finishing = false;
    }

    internal static void Tick(Action<CoopSaveUpdate> send) {
        if (_current is not { } current) return;
        if (_scene != SceneManager.GetActiveScene().handle) {
            Reset();
            return;
        }

        current.Tick(Playing() ? Time.unscaledDeltaTime : 0f, send, _finishing);
        _finishing = false;
        if (current.Opacity <= 0f) Reset();
    }
}
