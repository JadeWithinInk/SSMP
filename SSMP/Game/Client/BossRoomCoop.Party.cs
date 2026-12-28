using System.Collections.Generic;
using System.Linq;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SSMP.Game.Client;

using Fsm = HutongGames.PlayMaker.Fsm;
using FsmState = HutongGames.PlayMaker.FsmState;

internal partial class BossRoomCoop {
    private readonly Dictionary<string, ulong> _partyStarts = new();
    private readonly Dictionary<string, float> _partyRequested = new();
    private readonly HashSet<ulong> _partyFinished = [];
    private readonly HashSet<string> _confirmedArenaWins = [];
    internal System.Func<string, bool> SkippedCompletedArena = _ => false;
    private readonly Dictionary<Fsm, HeldStart> _partyEvents = new();
    private const string ArenaPrefix = "BattleScene:";
    internal static string ArenaPartyPath(string path) => ArenaPrefix + path;
    private HashSet<string> _partyDefeats = [];
    private float _checkPartyDefeats;
    private string? _dpsBossPath;
    private HashSet<string>? _dpsDefeats;

    private void BeginBossDps(BossRoom room) {
        if (room.Root == null || room.Root.gameObject.scene != SceneManager.GetActiveScene()) {
            return;
        }

        var path = GetRoomPath(room);
        if (_partyStarts.TryGetValue(path, out var fight) && _partyFinished.Contains(fight)) {
            return;
        }

        _dpsBossPath = path;
        _dpsDefeats = HasParty(path) ? null : new HashSet<string>(Save.CoopSave.GetDefeatRecords());
        EncounterDps.Begin(path);
    }

    private void FinishBossDps(string path) {
        if (_dpsBossPath == path) {
            _dpsBossPath = null;
            _dpsDefeats = null;
            EncounterDps.Finish(path);
        }
    }

    private bool WaitForPartyReply(Fsm fsm, FsmState state, string eventName) {
        if (StartParty(fsm)) {
            return false;
        }
        _partyEvents[fsm] = new HeldStart(state.Name, eventName);
        return true;
    }

    private bool _joinAngelIntro;

    private static bool IsBossRoot(GameObject owner) {
        var name = owner.name;
        return name.StartsWith(BossSceneNamePrefix, System.StringComparison.Ordinal) ||
               name == BayEncounters.TavernRoot && BayEncounters.InTavern(owner.scene.name);
    }

    private void JoinAngelIntro() {
        var intro = FindFsm("Boss Scene", "Intro Sequence");
        if (intro?.ActiveState is not { } state || state.Name == "Init") return;
        if (_heldEventStarts.ContainsKey(intro) || !BayEncounters.MayJoinIntro(state.Name) ||
            !IsHoldActive() || !_partyStarts.TryGetValue("Boss Scene", out var fight) || _partyFinished.Contains(fight)) {
            _joinAngelIntro = false;
            return;
        }
        if (!IsLocalHeroFree()) return;
        _joinAngelIntro = false;
        intro.SetState("Encounter Capture");
    }

    private void UpdateParty() {
        if (_joinAngelIntro) JoinAngelIntro();
        if (_partyEvents.Count > 0) {
            foreach (var (fsm, held) in _partyEvents.ToArray()) {
                if (fsm.GameObject == null || fsm.ActiveState?.Name != held.StateName) {
                    _partyEvents.Remove(fsm);
                } else if (GetBossRoom(fsm) is { } room && (HasParty(GetRoomPath(room)) ||
                    (AreAllInRoom(SignShape(room, fsm)) && StartParty(fsm)))) {
                    _partyEvents.Remove(fsm);
                    fsm.Event(held.EventName);
                }
            }
        }
        if (_rematch != null || (_partyStarts.Count == _partyFinished.Count && _dpsDefeats == null) ||
            Time.unscaledTime < _checkPartyDefeats) {
            return;
        }
        _checkPartyDefeats = Time.unscaledTime + 1f;
        foreach (var path in _confirmedArenaWins.Where(path => SkippedCompletedArena(path[ArenaPrefix.Length..])).ToArray()) {
            FinishParty(path);
        }
        var defeats = Save.CoopSave.GetDefeatRecords();
        if (_dpsBossPath is { } pathInFight && _dpsDefeats is { } before && defeats.Any(name => !before.Contains(name))) {
            FinishBossDps(pathInFight);
        }

        if (_partyStarts.Count == _partyFinished.Count) {
            return;
        }

        var newDefeat = defeats.FirstOrDefault(name => !_partyDefeats.Contains(name));
        if (newDefeat == null) {
            return;
        }
        _partyDefeats.UnionWith(defeats);
        // A save flag identifies a defeat, not which of two overlapping boss controllers it belongs to.
        var rooms = _partyStarts.Where(pair => !_partyFinished.Contains(pair.Value) &&
            !pair.Key.StartsWith(ArenaPrefix, System.StringComparison.Ordinal)).Take(2).ToArray();
        if (rooms.Length == 1) {
            FinishParty(rooms[0].Key, newDefeat);
        }
    }

    internal bool HasParty(string path) => _partyStarts.ContainsKey(path);

    internal bool StartParty(string path) {
        if (HasParty(path) || !_netClient.IsConnected || _playerData.Count == 0) {
            return true;
        }
        if (_partyRequested.TryGetValue(path, out var retry) && Time.unscaledTime < retry) {
            return false;
        }
        _partyRequested[path] = Time.unscaledTime + 0.5f;
        _netClient.UpdateManager.SetBossRoomUpdate(new BossRoomUpdate {
            Kind = BossRoomUpdateKind.RequestParty, SceneName = SceneManager.GetActiveScene().name, Path = path,
            Visit = ClientManager.RoomsEntered, Peers = _playerData.Keys.ToArray()
        });
        return false;
    }

    internal void FinishParty(string path, string defeat = "") {
        FinishBossDps(path);
        if (!_partyStarts.TryGetValue(path, out var fight) || !_partyFinished.Add(fight)) {
            return;
        }
        _confirmedArenaWins.Remove(path);
        _netClient.UpdateManager.SetBossRoomUpdate(new BossRoomUpdate {
            Kind = BossRoomUpdateKind.PartyFinished, SceneName = SceneManager.GetActiveScene().name, Path = path,
            Visit = ClientManager.RoomsEntered, Fight = fight, VariableName = defeat
        });
    }

    private string? PartyForController(string controller) =>
        _partyStarts.Keys.Where(path => controller == path || controller.StartsWith(path + "/", System.StringComparison.Ordinal))
            .OrderByDescending(path => path.Length).FirstOrDefault();

    private bool StartParty(Fsm fsm) => GetBossRoom(fsm) is not { } room || StartParty(GetRoomPath(room));
}
