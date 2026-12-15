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
    private static EncounterRound? _last;
    private static ulong _serial;
    private static bool _finishing;
    private static int _scene;
    private static HealthManager? _lethalTarget;
    private static int _lethalFrame;
    private static bool _oneMask;
    private static bool _confirmedBlow;
    internal static bool TracksHealth { get; set; }
    internal static Func<bool>? Paused { get; set; }
    internal static Func<string, string, ulong, EncounterRound?>? CreateRound { get; set; }
    internal static Action<CoopSaveUpdate>? SendFinal { get; set; }
    internal static EncounterRound? Current => _current;
    internal static EncounterRound? LastRound => _last;
    internal static EncounterReport? LastReport => _last?.Report;
    internal static bool Active => _current is { Running: true };
    internal static float Opacity => _current?.Opacity ?? 0f;
    internal static IReadOnlyList<(string Name, double Dps, bool Local)> Rows =>
        _current?.Rows ?? Array.Empty<(string, double, bool)>();

    internal static void Begin(string id, bool fromStart = true) {
        var scene = SceneManager.GetActiveScene();
        if (Active && _scene == scene.handle) {
            _current!.Promote(id);
            return;
        }

        if (SceneUtil.IsNonGameplayScene(scene.name)) return;
        _last?.Shortcut.Close();
        Reset();
        _scene = scene.handle;
        _current = CreateRound?.Invoke(scene.name, id, ++_serial);
        _current?.StartTracking(fromStart, TracksHealth);
    }

    internal static void Record(int amount) {
        if (Active && Playing()) _current!.Record(amount);
    }

    internal static void LethalHit(HealthManager target, bool local) {
        if (!Active || !Playing()) return;
        _lethalTarget = local ? target : null;
        _lethalFrame = Time.frameCount;
        var data = PlayerData.instance;
        _oneMask = data != null && data.health + data.healthBlue == 1;
        _confirmedBlow = false;
    }

    internal static void Hit() {
        if (Active && Playing()) _current!.Hit();
    }

    internal static void Parry() {
        if (Active && Playing()) _current!.Parry();
    }

    internal static void Down() {
        if (!_finishing) _current?.Down();
    }

    internal static void Revived() {
        if (!_finishing) _current?.Revived();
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
        if (!Active || defeated == null) return;
        var localBlow = _lethalTarget == defeated && _lethalFrame == Time.frameCount;
        if (_current!.Arena) {
            _confirmedBlow = localBlow;
            return;
        }

        if (_current.Id != EncounterRound.Title && !localBlow || !EnemyHealthBars.IsBoss(defeated)) return;
        foreach (var other in HealthManager.EnumerateActiveEnemies()) {
            if (other != null && other != defeated && !other.isDead && other.hp > 0 && EnemyHealthBars.IsBoss(other)) {
                return;
            }
        }

        _confirmedBlow = localBlow;
        if (_current.Id == EncounterRound.Title) _finishing = true;
    }

    internal static void Cancel(string id) {
        if (_current?.Id == id && !_finishing && Active) Reset();
    }

    internal static void CancelBoss() {
        if (_current is { Running: true, Arena: false } && !_finishing) Reset();
    }

    internal static void Defeat() {
        if (_current is not { Running: true } current) return;
        _finishing = false;
        current.Finish(false);
        _last = current;
        if (SendFinal != null) current.Tick(0f, SendFinal);
    }

    internal static void ClearHistory() {
        Reset();
        _last = null;
        SendFinal = null;
    }

    internal static void Reset() {
        _current = null;
        _finishing = false;
        _confirmedBlow = false;
        _lethalTarget = null;
    }

    internal static void Receive(CoopSaveUpdate update) {
        _current?.Receive(update);
        if (update.Sequence != 0 && update.Part != 0 && _last != _current) _last?.Receive(update);
    }

    internal static void Leave(ushort id) {
        _current?.Leave(id);
        if (_last != _current) _last?.Leave(id);
    }

    internal static void Tick(Action<CoopSaveUpdate> send) {
        if (_current is not { } current) return;
        if (_scene != SceneManager.GetActiveScene().handle) {
            Reset();
            return;
        }

        if (_finishing && _confirmedBlow && (!current.Arena || Time.frameCount == _lethalFrame)) {
            current.FinalBlow(_oneMask);
        }

        current.Tick(Playing() ? Time.unscaledDeltaTime : 0f, send, _finishing);
        if (_finishing) _last = current;
        _finishing = false;
        if (current.Opacity <= 0f) Reset();
    }
}
