using System;
using System.Collections.Generic;
using System.Linq;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal enum RematchPhase { Idle, Inviting, Loading, Fighting, Returning, Results }
internal enum RematchMode { Single, Series, Rush }

internal sealed record RematchPlan(RematchMode Mode, string[] Bosses, int Health, int Damage) {
    internal bool Valid => Health is >= 5 and <= 50 && Health % 5 == 0 &&
        Damage is >= 10 and <= 50 && Damage % 5 == 0 &&
        Bosses is { Length: > 0 and <= 48 } && Bosses.All(id => id is { Length: > 0 and <= 32 }) &&
        Mode switch {
            RematchMode.Single => Bosses.Length == 1,
            RematchMode.Series => Bosses.Length is >= 2 and <= 12,
            RematchMode.Rush => Bosses.Distinct(StringComparer.Ordinal).Count() == Bosses.Length,
            _ => false
        };
}

internal partial class CoopSave {
    private sealed class RematchRound(ulong key, ushort host, RematchPlan plan, string scene,
        Dictionary<ushort, string> peers, Action? unlock) {
        internal readonly ulong Key = key;
        internal readonly ushort Host = host;
        internal readonly RematchPlan Plan = plan;
        internal readonly string Scene = scene;
        internal readonly Dictionary<ushort, string> Peers = peers;
        internal readonly Action? Unlock = unlock;
        internal readonly HashSet<ushort> Responses = [];
        internal bool Leader => Host == CoopTargets.Everyone;
        internal RematchPhase Phase = RematchPhase.Inviting;
        internal int Index;
        internal int ReadyCount;
        internal bool Ready;
        internal bool Cancelled;
        internal bool Disconnected;
        internal bool Restored;
        internal bool? Won;
        internal float Deadline = Time.realtimeSinceStartup + 90;
        internal float LastTick;
        internal double Seconds;
        internal long Elapsed => System.Math.Max(1L, (long) System.Math.Round(Seconds * 1000));
        internal ulong Epoch => Key + (ulong) (Index * 2);
    }

    private RematchRound? _rematch;
    internal Func<ushort[], Action?>? HoldRematchLobby { get; set; }
    internal Func<string, bool>? EnterRematchArena { get; set; }
    internal Action? LeaveRematchArena { get; set; }
    internal Action? CloseRematchMenu { get; set; }
    internal Func<bool>? RematchPaused { get; set; }
    internal Func<float>? RematchHealthSetting { get; set; }
    internal int RematchDefaultHealth => System.Math.Min(50, System.Math.Max(5,
        (int) System.Math.Round((RematchHealthSetting?.Invoke() ?? 1f) * 2, MidpointRounding.AwayFromZero) * 5));
    internal RematchPhase RematchState => _rematch?.Phase ?? RematchPhase.Idle;
    internal bool RematchBusy => RematchProtected || RematchState is not (RematchPhase.Idle or RematchPhase.Results);
    internal bool RematchReady => _rematch?.Ready == true;
    internal int RematchCount => _rematch?.ReadyCount ?? 0;
    internal int RematchTotal => (_rematch?.Peers.Count ?? 0) + 1;
    internal int RematchIndex => _rematch?.Index ?? 0;
    internal RematchPlan? RematchPlan => _rematch?.Plan;
    internal string RematchResult { get; private set; } = "";
    internal string RematchNotice { get; private set; } = "";
    internal float? RematchHealth => _rematch is { Phase: RematchPhase.Loading or RematchPhase.Fighting } round
        ? round.Plan.Health / 10f : null;

    private int RematchDamage(int amount) =>
        amount > 0 && _rematch is { Phase: RematchPhase.Loading or RematchPhase.Fighting } round
            ? (int) System.Math.Min(int.MaxValue, ((long) amount * round.Plan.Damage + 9) / 10) : amount;

    internal string RematchUnavailableReason {
        get {
            if (!_netClient.IsConnected || _playerData.Count == 0 || QuickSlot < 1) {
                return Lang.Pick("Join a co-op save with a teammate.", "请和队友一起进入联机存档。");
            }
            if (SteelPending || !CanPlayRematch) {
                return Lang.Pick("Rematches need a normal save and all save protections.",
                    "重战仅限普通档，需能完整保护冒险进度。");
            }
            if (QuickBusy || IsLeavingOnDebugTrip?.Invoke() == true) {
                return Lang.Pick("Wait for the current action to finish.", "请等当前操作完成。");
            }
            return "";
        }
    }

    internal bool RematchAvailable => RematchUnavailableReason.Length == 0;

    internal (string Id, string Name)[] RematchChoices() =>
        QuickIsHost && RematchAvailable ? RematchCatalog.Choices() : [];

    private bool RematchTeamReady(string scene) {
        if (!RematchCanGather || !QuickTeamInScene(scene) || scene != SceneUtil.GetCurrentSceneName()) return false;
        var keys = new HashSet<string>(StringComparer.Ordinal) { LocalKey };
        return !string.IsNullOrWhiteSpace(LocalKey) &&
            _playerData.Values.All(p => !string.IsNullOrWhiteSpace(p.SaveKey) && keys.Add(p.SaveKey));
    }

    private bool Unlocked(RematchPlan plan) {
        var unlocked = RematchCatalog.Choices().Select(c => c.Id).ToArray();
        return plan.Mode == RematchMode.Rush ? unlocked.SequenceEqual(plan.Bosses) : plan.Bosses.All(unlocked.Contains);
    }

    private RematchRound OpenRematch(ulong key, ushort host, RematchPlan plan, string scene, Action? release) {
        ClearQuickRequest();
        RematchResult = "";
        RematchNotice = "";
        _quickLastRound = key + (ulong) (2 * plan.Bosses.Length - 1);
        return _rematch = new RematchRound(key, host, plan, scene,
            _playerData.ToDictionary(pair => pair.Key, pair => pair.Value.SaveKey), release);
    }

    internal void InviteRematch(RematchPlan plan) {
        void NotReady(string message) {
            RematchNotice = message;
            if (RematchState != RematchPhase.Results) QuickNotice?.Invoke(message);
        }
        if (!QuickIsHost || !plan.Valid || !RematchAvailable || !Unlocked(plan)) {
            NotReady(Lang.Pick("This challenge is unavailable.", "当前无法进行这项挑战。"));
            return;
        }
        var scene = SceneUtil.GetCurrentSceneName();
        if (!RematchTeamReady(scene) || plan.Bosses.Any(id => RematchCatalog.SceneOf(id) == scene)) {
            NotReady(Lang.Pick("Gather outside the selected arenas in the same room.",
                "请全员在所选战斗场地以外的同一房间集合。"));
            return;
        }
        var unlock = HoldRematchLobby?.Invoke(_playerData.Keys.ToArray());
        if (unlock == null) {
            NotReady(Lang.Pick("Wait for everyone to finish joining.", "请等全队完成入场。"));
            return;
        }
        var round = OpenRematch(NextQuickId(_quickLastRound), CoopTargets.Everyone,
            plan with { Bosses = plan.Bosses.ToArray() }, scene, unlock);
        var invite = Message(round, QuickAction.RematchInvite);
        invite.Scene = scene;
        invite.Names = [.. plan.Bosses];
        invite.Amounts = [(int) plan.Mode, plan.Health, plan.Damage, RematchTotal];
        Send(invite);
    }

    internal void AcceptRematch() {
        if (_rematch is not { Phase: RematchPhase.Inviting, Ready: false, Cancelled: false } round) return;
        try {
            if (!CanPlayRematch || !RematchTeamReady(round.Scene) || round.Leader && !Unlocked(round.Plan)) {
                throw new InvalidOperationException(Lang.Pick("The team or save changed.", "队伍或存档已变化。"));
            }
            CaptureRematch(round.Scene);
            round.Ready = true;
            if (round.Leader) CountReady(round);
            else Send(Message(round, QuickAction.RematchReady));
        } catch (Exception ex) {
            QuickNotice?.Invoke(ex.Message);
            ExitRematch();
        }
    }

    private void CountReady(RematchRound round) {
        round.ReadyCount = round.Responses.Count + (round.Ready ? 1 : 0);
        if (round.ReadyCount == RematchTotal) {
            if (!RematchTeamReady(round.Scene) || !Unlocked(round.Plan)) ExitRematch();
            else LaunchRematch(round);
        } else {
            var status = Message(round, QuickAction.RematchStatus);
            status.Sequence = (ulong) round.ReadyCount;
            Send(status);
        }
    }
}
