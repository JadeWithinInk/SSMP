using System;
using System.Linq;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client;

internal partial class BossRoomCoop {
    private sealed class RematchVisit(RematchCatalog.Target target, DebugFight fight) {
        internal readonly RematchCatalog.Target Target = target;
        internal readonly DebugFight Fight = fight;
        internal readonly int Origin = SceneManager.GetActiveScene().handle;
        internal readonly float Deadline = Time.realtimeSinceStartup + 120f;
        internal int? Scene;
        internal GameObject? Controller;
        internal string? Error;
        internal bool Placed;
        internal bool ObservedStart;
        internal bool Started;
        internal bool JudgeDefeated;
        internal bool Finished;
    }

    private RematchVisit? _rematch;
    internal Func<bool>? RematchProtected { get; set; }
    internal Action? RematchStarted { get; set; }
    internal Action? RematchWon { get; set; }
    internal Action? RematchFailed { get; set; }

    private bool ProtectRematch => _rematch != null || RematchProtected?.Invoke() == true;

    private bool IgnoreRematchRecord(BossRoomUpdateKind kind) => Save.RematchTraffic.Blocks(kind) && ProtectRematch;

    private static DebugFight? RematchFight(RematchCatalog.Target target) =>
        Array.Find(DebugBosses, fight => fight.Scene == target.Scene && fight.Place == DebugPlace.Point &&
            fight.Records.Contains(target.Defeat) &&
            (target.Id != "trobbio" || fight.Path == "Grand Stage Scene/Boss Scene Trobbio"));

    internal static bool SupportsRematch(RematchCatalog.Target target) {
        if (RematchFight(target) is not { } fight || !RematchCatalog.HasScene(fight.Scene) ||
            target.Id == "dancers" && !RematchCatalog.HasScene("Cog_Dancers_boss") ||
            !fight.Records.All(key => typeof(PlayerData).GetField(key.TrimStart('+'))?.FieldType == typeof(bool))) {
            return false;
        }

        return fight.Room == fight.Scene || LoaderSceneField != null && LoaderOtherSceneField != null &&
            LoaderOtherField != null && LoaderBlacklistField != null && RematchCatalog.HasScene(fight.Room);
    }

    internal bool BeginRematch(string id) {
        if (_rematch != null || RematchProtected?.Invoke() != true || !_netClient.IsConnected ||
            _debugTravelling || _debugPlacing || _processEventHook == null || _switchStateHook == null ||
            !RematchCatalog.Available(id) || RematchCatalog.Find(id) is not { } target ||
            RematchFight(target) is not { } fight || fight.Scene != fight.Room && _debugLoaderHook == null) {
            return false;
        }

        var manager = global::GameManager.UnsafeInstance;
        var hero = HeroController.UnsafeInstance;
        if (manager == null || manager.IsInSceneTransition || hero == null || hero.cState.dead) return false;

        try {
            _rematch = new RematchVisit(target, fight);
            PlayerData.instance.blackThreadWorld = false;
            foreach (var key in fight.Records) {
                PlayerData.instance.SetBool(key.TrimStart('+'), key[0] == '+');
            }
            if (PlayerData.instance.GetBool(target.Defeat)) {
                throw new InvalidOperationException("Could not prepare the temporary defeat record.");
            }

            SceneManager.sceneLoaded += LoadRematchRoom;
            MonoBehaviourUtil.Instance.OnUpdateEvent += UpdateRematch;
            hero.RecordLeaveSceneCState();
            manager.BeginSceneTransition(new global::GameManager.SceneLoadInfo {
                SceneName = fight.Scene, EntryGateName = fight.Gate, WaitForSceneTransitionCameraFade = true
            });
            if (manager.IsInSceneTransition) return true;
            Logger.Warn($"Rematch '{id}' could not enter '{fight.Scene}'.");
        } catch (Exception e) {
            Logger.Warn($"Could not begin rematch '{id}': {e}");
        }
        EndRematch();
        return false;
    }

    internal void EndRematch() {
        if (_rematch == null) return;
        _rematch = null;
        SceneManager.sceneLoaded -= LoadRematchRoom;
        MonoBehaviourUtil.Instance.OnUpdateEvent -= UpdateRematch;
    }

    private void LoadRematchRoom(Scene scene, LoadSceneMode mode) {
        if (_rematch is not { Finished: false, Error: null } visit || scene.handle == visit.Origin) return;
        var fight = visit.Fight;
        try {
            if (IsScene(scene.name, fight.Scene)) {
                visit.Scene = scene.handle;
                if (!scene.GetRootGameObjects().Any(root =>
                        root.GetComponentsInChildren<TransitionPoint>(true).Any(gate => gate.gameObject.name == fight.Gate))) {
                    visit.Error = $"Missing entrance '{fight.Gate}' in '{fight.Scene}'.";
                    return;
                }
            }
            if (!IsScene(scene.name, fight.Room)) return;
            var controller = FindIn(scene, fight.Path);
            var spawned = visit.Target.Id == "dancers";
            if (controller == null || controller.GetComponentInChildren<PlayMakerFSM>(true) == null ||
                !spawned && controller.GetComponentInChildren<HealthManager>(true) == null) {
                visit.Error = $"Missing boss or controller '{fight.Path}' in '{fight.Room}'.";
                return;
            }

            visit.Controller = controller;
            ForgetDebugSaves(controller);
            OpenDebugGates(scene, controller);
            if (fight.Director is { } director && !DirectDebugRoom(scene, director)) {
                visit.Error = $"Could not select the fight in '{fight.Room}'.";
            }
        } catch (Exception e) {
            visit.Error = e.Message;
        }
    }

    private void UpdateRematch() {
        if (_rematch is not { Finished: false } visit) return;
        try {
            if (visit.Error != null) throw new InvalidOperationException(visit.Error);
            if (!_netClient.IsConnected || RematchProtected?.Invoke() != true) {
                throw new InvalidOperationException("The challenge session ended.");
            }
            if (!visit.Started && Time.realtimeSinceStartup >= visit.Deadline) {
                throw new TimeoutException("The boss did not start in time.");
            }
            var scene = SceneManager.GetActiveScene();
            if (!visit.Placed && (scene.handle == visit.Origin ||
                visit.Scene == null && IsScene(scene.name, visit.Fight.Scene))) return;
            var manager = global::GameManager.UnsafeInstance;
            if (manager == null || scene.handle != visit.Scene || visit.Placed && manager.IsInSceneTransition) {
                throw new InvalidOperationException("The party left the challenge room.");
            }

            if (!visit.Placed) {
                if (manager.IsInSceneTransition || !manager.HasFinishedEnteringScene || visit.Controller == null) return;
                if (!visit.ObservedStart) {
                    if (!IsLocalHeroFree()) return;
                    SwitchDebugFightOn(visit.Controller);
                    PlaceOnGround(HeroController.instance, visit.Fight.StandOver, StartRangeOf(visit.Controller));
                }
                visit.Placed = true;
                SceneManager.sceneLoaded -= LoadRematchRoom;
            }
            if (!visit.Started && (visit.ObservedStart || HasParty(visit.Fight.Path))) {
                visit.Started = true;
                RematchStarted?.Invoke();
                if (_rematch != visit) return;
            }
            var defeated = visit.Target.Id == "judge" ? visit.JudgeDefeated : PlayerData.instance.GetBool(visit.Target.Defeat);
            if (visit.Started && defeated) {
                visit.Finished = true;
                FinishParty(visit.Fight.Path, visit.Target.Defeat);
                RematchWon?.Invoke();
            } else if (visit.Controller == null) {
                throw new InvalidOperationException("The boss controller was unloaded.");
            }
        } catch (Exception e) {
            visit.Finished = true;
            Logger.Warn($"Rematch '{visit.Target.Id}' interrupted: {e}");
            RematchFailed?.Invoke();
        }
    }
}
