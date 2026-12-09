using System.Collections;
using System.Linq;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal static class ShellwoodAmbush {
    internal const string Room = "Shellwood_14";
    internal const string Path = "Ambush Scene";
    internal const string Machine = "Control";
    internal const string Start = "Ambush Pause";
    internal const string Return = "Re Ambush";

    internal static bool Matches(string scene, string path, string fsm) =>
        scene == Room && path == Path && fsm == Machine;

    internal static string? Snapshot(string? state, bool askIfIdle = false) => state switch {
        Start or "Ambush Antic" => Start,
        "Enemies Enter" or Return => Return,
        _ => askIfIdle ? "Idle" : null
    };

    internal enum Replay { Wait, Apply, Ignore }

    internal static Replay Decide(string? local, string incoming) => (local, incoming) switch {
        (_, not (Start or Return)) => Replay.Ignore,
        (null or "" or "Pause" or "Init", _) => Replay.Wait,
        ("Idle", _) => Replay.Apply,
        _ => Replay.Ignore
    };
}

internal partial class CoopSave {
    private static bool IsShellwoodController(GameObject controller, string fsm) =>
        controller != null && controller.transform.parent == null &&
        ShellwoodAmbush.Matches(controller.scene.name, ScenePath.GetIndexedName(controller.transform), fsm);

    private static CoopSaveUpdate ShellwoodUpdate(string state) => new() {
        Kind = CoopSaveUpdateKind.WorldTrigger,
        Scene = ShellwoodAmbush.Room,
        ObjectPath = ShellwoodAmbush.Path,
        FsmName = ShellwoodAmbush.Machine,
        StateName = state
    };

    private static PlayMakerFSM? ShellwoodController() =>
        ScenePath.Find(ShellwoodAmbush.Path, ShellwoodAmbush.Room)?.GetComponents<PlayMakerFSM>()
            .FirstOrDefault(fsm => fsm.FsmName == ShellwoodAmbush.Machine && fsm.isActiveAndEnabled);

    private void SendShellwoodAmbushTo(ClientPlayerData member, bool askIfIdle = false) {
        if (_activeSceneName != ShellwoodAmbush.Room || !member.IsInLocalScene ||
            !_checkedMembers.Contains(member.Id) || IsLeavingOnDebugTrip?.Invoke() == true) {
            return;
        }

        var state = ShellwoodAmbush.Snapshot(ShellwoodController()?.ActiveStateName, askIfIdle);
        if (state == null) {
            return;
        }

        var update = ShellwoodUpdate(state);
        update.TargetId = member.Id;
        Send(update);
    }

    private IEnumerator ReplayShellwoodAmbush(ClientPlayerData member, CoopSaveMarker marker, string state) {
        var room = SceneManager.GetActiveScene();
        var deadline = Time.unscaledTime + WorldTriggerRetryTime;
        while (room.name == ShellwoodAmbush.Room && SceneManager.GetActiveScene() == room &&
               member.IsInLocalScene && _checkedMembers.Contains(member.Id) && GetCurrentMarker() == marker &&
               _playerData.TryGetValue(member.Id, out var connected) && connected == member &&
               Time.unscaledTime <= deadline) {
            var controller = ShellwoodController();
            var replay = ShellwoodAmbush.Decide(controller?.ActiveStateName, state);
            if (replay == ShellwoodAmbush.Replay.Ignore || controller != null && controller.gameObject.scene != room) {
                yield break;
            }

            if (replay == ShellwoodAmbush.Replay.Apply) {
                if (controller != null && controller.GetStateOrNull(state) != null) {
                    _replayingWorldTrigger = true;
                    try {
                        controller.SetStateAsItRuns(state);
                        if (state == ShellwoodAmbush.Return) {
                            PlayerData.instance.SetBool("shellwood14_ambushed", true);
                        }
                        Logger.Info($"[Shellwood ambush] Applied '{state}' from {member.Username}");
                    } finally {
                        _replayingWorldTrigger = false;
                    }
                }
                yield break;
            }

            yield return null;
        }
    }
}
