using System;
using System.IO;
using System.Linq;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private static CoopSaveUpdate Message(RematchRound round, QuickAction action) {
        var packet = QuickPacket(action, round.Host, round.Key);
        packet.PartCount = (ushort) round.Index;
        return packet;
    }

    private void LaunchRematch(RematchRound round) {
        if (round.Phase == RematchPhase.Returning) round.Index++;
        round.Phase = RematchPhase.Loading;
        round.Deadline = Time.realtimeSinceStartup + 150;
        round.Responses.Clear();
        round.Restored = false;
        round.Won = null;
        round.ReadyCount = RematchTotal;
        if (round.Leader) Send(Message(round, QuickAction.RematchEnter));
        try {
            _netClient.BeginQuickEpoch(round.Epoch, round.Peers.Keys);
            if (round.Cancelled) {
                Send(Message(round, QuickAction.RematchCancel));
                round.Deadline = Time.realtimeSinceStartup + 15;
                return;
            }
            StartRematchRuntime();
            if (!round.Ready || SceneUtil.GetCurrentSceneName() != round.Scene ||
                EnterRematchArena?.Invoke(round.Plan.Bosses[round.Index]) != true) ExitRematch();
        } catch (Exception ex) {
            Logger.Warn("Could not enter the rematch: " + ex.Message);
            ExitRematch();
        }
    }

    internal void RematchStarted() {
        if (_rematch is not { Phase: RematchPhase.Loading, Cancelled: false } round) return;
        round.Phase = RematchPhase.Fighting;
        round.LastTick = Time.realtimeSinceStartup;
        if (!round.Leader) {
            Send(Message(round, QuickAction.RematchStarted));
            round.Deadline = float.PositiveInfinity;
        } else CheckStarters(round);
    }

    private void CheckStarters(RematchRound round) {
        if (round.Phase != RematchPhase.Fighting || round.Responses.Count != round.Peers.Count) return;
        round.Deadline = float.PositiveInfinity;
        if (round.Won == true) FinishLeg(round, true);
    }

    private void CountFightTime(RematchRound round) {
        var now = Time.realtimeSinceStartup;
        if (round.Won == null && RematchPaused?.Invoke() != true) round.Seconds += System.Math.Max(0, now - round.LastTick);
        round.LastTick = now;
    }

    internal void RematchWon() {
        if (_rematch is not { Leader: true, Phase: RematchPhase.Fighting, Cancelled: false, Won: null } round) return;
        CountFightTime(round);
        round.Won = true;
        CheckStarters(round);
    }

    private void RematchWiped() {
        if (_rematch is not { Phase: RematchPhase.Fighting or RematchPhase.Loading, Cancelled: false } round) return;
        if (!round.Leader) {
            Send(Message(round, QuickAction.RematchWipe));
            return;
        }
        if (round.Won == true) return;
        if (round.Phase == RematchPhase.Fighting) CountFightTime(round);
        FinishLeg(round, false);
    }

    private void FinishLeg(RematchRound round, bool? won) {
        var packet = Message(round, QuickAction.RematchReturn);
        packet.StateName = won == true ? "won" : won == false ? "lost" : "cancel";
        packet.Sequence = (ulong) round.Elapsed;
        Send(packet);
        ReturnFromRematch(round, won);
    }

    private void ReturnFromRematch(RematchRound round, bool? won) {
        round.Phase = RematchPhase.Returning;
        round.Cancelled |= won == null;
        round.Won = won;
        round.Deadline = Time.realtimeSinceStartup + 110;
        round.Responses.Clear();
        try {
            LeaveRematchArena?.Invoke();
            if (!round.Disconnected) _netClient.BeginQuickEpoch(round.Epoch + 1, round.Peers.Keys);
            RestoreRematch(ok => {
                if (_rematch != round || round.Phase != RematchPhase.Returning) return;
                if (!ok) {
                    AbortRestore(round);
                    return;
                }
                round.Restored = true;
                if (round.Disconnected) CompleteRematch(round);
                else if (round.Leader) CheckReturns(round);
                else Send(Message(round, QuickAction.RematchReturned));
            });
        } catch (Exception ex) {
            Logger.Warn("Rematch return failed: " + ex.Message);
            AbortRestore(round);
        }
    }

    private void AbortRestore(RematchRound round) {
        if (_rematch != round) return;
        _rematch = null;
        if (!round.Disconnected) Send(Message(round, round.Leader ? QuickAction.RematchRelease : QuickAction.RematchCancel));
        round.Unlock?.Invoke();
        FailRematchRestore();
    }

    private void CheckReturns(RematchRound round) {
        if (!round.Restored || round.Peers.Keys.Any(id => _playerData.ContainsKey(id) && !round.Responses.Contains(id))) return;
        round.Cancelled |= !SameTeam(round);
        if (!round.Cancelled && round.Won == true && round.Index + 1 < round.Plan.Bosses.Length) {
            LaunchRematch(round);
            return;
        }
        ReleaseRematch(round);
    }

    private void ReleaseRematch(RematchRound round) {
        long best = 0;
        if (!round.Cancelled && round.Won is { } won) {
            try {
                best = RematchScores.Record(Path.Combine(FileUtil.GetConfigPath(), "rematch-scores"),
                    round.Plan, round.Peers.Values.Append(LocalKey), round.Elapsed, won);
            } catch (Exception ex) {
                best = -1;
                Logger.Warn("Rematch score unavailable: " + ex.Message);
            }
        }
        var release = Message(round, QuickAction.RematchRelease);
        release.StateName = round.Cancelled ? "cancel" : "done";
        release.Sequence = best < 0 ? ulong.MaxValue : (ulong) best;
        Send(release);
        CompleteRematch(round, best);
    }

    private void CompleteRematch(RematchRound round, long best = 0) {
        try {
            _rematch = null;
            if (RematchProtected) DiscardRematch();
            if (round.Restored && _netClient.IsConnected) _netClient.UpdateManager.SetSceneResyncRequest();
            if (round.Cancelled || round.Disconnected || RematchProtected || round.Won is not { } won) return;
            static string Duration(long ms) => ms <= 0 ? "—" : $"{ms / 60000:00}:{ms / 1000 % 60:00}.{ms % 1000:000}";
            var result = won ? Lang.Pick("Victory", "胜利") : Lang.Pick("Defeat", "团灭");
            var record = best < 0 ? Lang.Pick("Score not saved", "成绩保存失败")
                : Lang.Pick("Team best", "本队最佳") + "  " + Duration(best);
            RematchResult = result + "  ·  " + Duration(round.Elapsed) + "\n" + record;
            round.Phase = RematchPhase.Results;
            _rematch = round;
        } finally {
            round.Unlock?.Invoke();
        }
    }

    internal void ExitRematch() {
        if (_rematch is not { } round) return;
        if (round.Phase == RematchPhase.Results) {
            _rematch = null;
            CloseRematchMenu?.Invoke();
            return;
        }
        if (round.Cancelled) return;
        round.Cancelled = true;
        if (!round.Leader) {
            Send(Message(round, QuickAction.RematchCancel));
            if (round.Phase != RematchPhase.Returning) round.Deadline = Time.realtimeSinceStartup + 15;
        } else if (round.Phase == RematchPhase.Inviting) ReleaseRematch(round);
        else if (round.Phase == RematchPhase.Returning) CheckReturns(round);
        else FinishLeg(round, null);
    }

    internal void LeaveRematchForMenu() {
        var round = _rematch;
        _rematch = null;
        if (round != null && round.Phase != RematchPhase.Results) {
            LeaveRematchArena?.Invoke();
            round.Unlock?.Invoke();
        }
    }

    private void DisconnectRematch() {
        if (_rematch is not { } round) return;
        round.Cancelled = round.Disconnected = true;
        if (round.Phase is RematchPhase.Fighting or RematchPhase.Loading) ReturnFromRematch(round, null);
        else if (round.Phase == RematchPhase.Results) _rematch = null;
        else if (round.Phase == RematchPhase.Inviting || round.Restored) CompleteRematch(round);
    }

    private bool SameTeam(RematchRound round) =>
        (round.Peers.Count == _playerData.Count || !round.Leader && round.Restored) &&
        round.Peers.All(p => _playerData.TryGetValue(p.Key, out var current) && p.Value == current.SaveKey);

    private void TickRematch() {
        if (_rematch is not { } round) return;
        if (!_netClient.IsConnected && !round.Disconnected) {
            DisconnectRematch();
            return;
        }
        if (!round.Cancelled && (!SameTeam(round) ||
            round.Phase == RematchPhase.Inviting && !RematchTeamReady(round.Scene))) {
            ExitRematch();
            return;
        }
        if (round is { Leader: true, Phase: RematchPhase.Returning, Restored: true, Cancelled: true }) {
            CheckReturns(round);
            if (_rematch != round) return;
        }
        if (round.Phase == RematchPhase.Fighting && round.Leader) CountFightTime(round);
        if (Time.realtimeSinceStartup < round.Deadline) return;
        if (round.Phase == RematchPhase.Returning) {
            round.Cancelled = true;
            if (!round.Restored) AbortRestore(round);
            else if (round.Leader) ReleaseRematch(round);
            else CompleteRematch(round);
        } else if (round.Cancelled && !round.Leader) {
            DisconnectQuickSession?.Invoke();
            DisconnectRematch();
        } else ExitRematch();
    }

    private void ReceiveRematch(ClientPlayerData sender, QuickAction action, CoopSaveUpdate packet) {
        if (!QuickAuthority.MaySend(action, !QuickIsHost, QuickIsHost)) return;
        if (action == QuickAction.RematchInvite) {
            if (packet.Key <= _quickLastRound || packet.Key > long.MaxValue - 100L ||
                _quickHostKey.Length != 0 && _quickHostKey != sender.SaveKey) return;
            if (packet.Amounts is [var mode, var health, var damage, var total] && total == _playerData.Count + 1 &&
                packet.Names is { Count: > 0 and <= 48 } && RematchAvailable && RematchTeamReady(packet.Scene)) {
                var plan = new RematchPlan((RematchMode) mode, packet.Names.ToArray(), health, damage);
                if (plan.Valid && plan.Bosses.All(id => RematchCatalog.Available(id) &&
                        RematchCatalog.SceneOf(id) != packet.Scene)) {
                    OpenRematch(packet.Key, sender.Id, plan, packet.Scene, null);
                    return;
                }
            }
            Send(QuickPacket(QuickAction.RematchCancel, sender.Id, packet.Key));
            return;
        }
        if (_rematch is not { } round || packet.Key != round.Key || round.Phase == RematchPhase.Results ||
            !round.Peers.TryGetValue(sender.Id, out var key) || sender.SaveKey != key ||
            !round.Leader && sender.Id != round.Host || round.Disconnected) return;
        if (action == QuickAction.RematchEnter) {
            if (round.Phase == RematchPhase.Inviting && packet.PartCount == 0 && round.Ready ||
                round.Phase == RematchPhase.Returning && round.Restored && packet.PartCount == round.Index + 1 &&
                packet.PartCount < round.Plan.Bosses.Length && round.Won == true) LaunchRematch(round);
            return;
        }
        if (packet.PartCount != round.Index) return;
        switch (action) {
            case QuickAction.RematchReady when round.Phase == RematchPhase.Inviting:
                if (round.Responses.Add(sender.Id)) CountReady(round);
                break;
            case QuickAction.RematchStatus when round.Phase == RematchPhase.Inviting:
                if (packet.Sequence < (ulong) RematchTotal) round.ReadyCount = System.Math.Max(round.ReadyCount, (int) packet.Sequence);
                break;
            case QuickAction.RematchStarted when round.Phase is RematchPhase.Loading or RematchPhase.Fighting:
                if (round.Responses.Add(sender.Id)) CheckStarters(round);
                break;
            case QuickAction.RematchWipe:
                RematchWiped();
                break;
            case QuickAction.RematchCancel:
                ExitRematch();
                break;
            case QuickAction.RematchReturn when round.Phase is RematchPhase.Loading or RematchPhase.Fighting:
                round.Seconds = packet.Sequence / 1000d;
                ReturnFromRematch(round, packet.StateName switch { "won" => true, "lost" => false, _ => null });
                break;
            case QuickAction.RematchReturned when round.Phase == RematchPhase.Returning:
                if (round.Responses.Add(sender.Id)) CheckReturns(round);
                break;
            case QuickAction.RematchRelease:
                round.Cancelled |= packet.StateName != "done";
                if (round.Phase == RematchPhase.Inviting || round.Restored) {
                    CompleteRematch(round, packet.Sequence <= long.MaxValue ? (long) packet.Sequence : -1);
                } else DisconnectRematch();
                break;
        }
    }
}
