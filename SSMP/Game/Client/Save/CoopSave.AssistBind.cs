using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using MonoMod.RuntimeDetour;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    private sealed class AidCast(Fsm bind, ushort target, string token, PlayerData owner, ulong number) {
        internal readonly Fsm Bind = bind;
        internal readonly ushort Target = target;
        internal readonly string Token = token;
        internal readonly PlayerData Owner = owner;
        internal readonly ulong Number = number;
        internal readonly AidPayment Payment = new();
        internal float SentAt;
        internal float Issued;
        internal string Scene = "";
    }

    private Hook? _aidHook;
    private AidCast? _aidCast;
    private AidCast? _sentAid;
    private ulong _aidNumber;
    private readonly Dictionary<ushort, AidReceipt> _aidReceipts = [];

    private bool AidEnabled => _aidHook != null && InActionSession && _actionCheck == _checkKey &&
        _actionRoom == ClientManager.RoomsEntered &&
        ActionSettings() is { CoopActions: true, CoopHeal: true };

    private bool HoldCoopBind(Fsm bind) {
        if (!AidEnabled || !_modSettings.Keybinds.CoopAction.IsPressed) return false;
        if (_tether.Mode != TetherMode.Idle || _carry.Peer != null) return true;
        var hero = HeroController.instance;
        if (bind.GameObject != hero.gameObject) return false;
        var data = PlayerData.instance;
        if (_sentAid != null || _aidCast != null || !PlayingActions(hero) || !CoopInput(hero) ||
            hero.cState.isMaggoted || data.disableSilkAbilities || data.IsAnyCursed || data.silk < SilkSpool.BindCost ||
            !hero.CanBind() || FindAidTarget(hero) is not { } target ||
            bind.Variables.FindFsmBool("Skip Heal") == null || bind.Variables.FindFsmInt("Heal Amount") == null) {
            return true;
        }
        _aidCast = new AidCast(bind, target, _vitals[target].AidToken, data, ++_aidNumber);
        return false;
    }

    private void OnAidState(Action<FsmState> orig, FsmState state) {
        if (_aidCast is not { } cast || state.Fsm != cast.Bind) {
            if (state.Name is "Bind Start" or "Heal" && state.Fsm?.Name == "Bind") {
                ObserveTwinBind(orig, state);
            } else {
                orig(state);
            }
            return;
        }

        var vars = cast.Bind.Variables;
        switch (state.Name) {
            case "Can Quick Craft?":
                foreach (var name in NormalBindFlags) {
                    if (vars.FindFsmBool(name) is { } flag) flag.Value = false;
                }
                break;
            case "Quick Craft?":
                if (vars.FindFsmBool("Was Up Pressed") is { } up) up.Value = false;
                break;
            case "Bind Start":
                if (vars.FindFsmInt("Bind Amount") is { } amount) amount.Value = 1;
                vars.FindFsmInt("Heal Amount").Value = 0;
                var before = cast.Owner.silk;
                orig(state);
                cast.Payment.Record(before, cast.Owner.silk);
                if (cast.Payment.Cancelled) RefundAid(cast);
                return;
            case "Heal":
                var skip = vars.FindFsmBool("Skip Heal");
                var skipped = skip.Value;
                vars.FindFsmInt("Heal Amount").Value = 0;
                _aidCast = null;
                skip.Value = true;
                try {
                    orig(state);
                } finally {
                    skip.Value = skipped;
                }
                if (!skipped) FinishAid(cast);
                return;
            case "Leave Scene Bind?":
                vars.FindFsmInt("Heal Amount").Value = 0;
                RefundAid(cast);
                _aidCast = null;
                break;
            default:
                if (AidPayment.EndsCast(state.Name, state.Name == "Cancel All" &&
                    vars.FindFsmBool("Do Bind") is { Value: true })) _aidCast = null;
                break;
        }
        orig(state);
    }

    private static readonly string[] NormalBindFlags = [
        "Is Witch Equipped", "Is Warrior Equipped", "Is Shaman Equipped", "Is Seafarer Equipped",
        "Is Seafarer V2 Equipped", "Is Any Seafarer Equipped"
    ];

    private void FinishAid(AidCast cast) {
        if (!AidEnabled || cast.Payment.Cancelled || cast.Payment.Paid == 0 || !PlayingActions(HeroController.instance) ||
            !AidCandidate(cast.Target, HeroController.instance, out _) || _vitals[cast.Target].AidToken != cast.Token) {
            RefundAid(cast);
            return;
        }

        cast.Issued = _vitals[cast.Target].Issued;
        cast.Scene = SceneUtil.GetCurrentSceneName();
        _sentAid = cast;
        SendAid(cast);
    }

    private void SendAid(AidCast cast) {
        cast.SentAt = Time.unscaledTime;
        Send(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.CoopAid, TargetId = cast.Target, Key = _checkKey,
            Scene = cast.Scene, Sequence = cast.Number, Part = (ushort) AidMessage.Request,
            PartnerKey = cast.Token, PlayTime = cast.Issued
        });
    }

    private void ReceiveAid(CoopSaveUpdate update) {
        var id = update.PlayerId;
        if (update.Key == 0 || update.Key != _checkKey || !_checkedMembers.Contains(id) || update.Sequence == 0) return;
        if ((AidMessage) update.Part is AidMessage.Applied or AidMessage.Declined) {
            if (_sentAid is not { } sent || sent.Target != id || sent.Token != update.PartnerKey ||
                sent.Number != update.Sequence) return;
            _sentAid = null;
            if ((AidMessage) update.Part == AidMessage.Declined) RefundAid(sent);
            return;
        }
        if (update.Part != (ushort) AidMessage.Request || update.PartnerKey.Length != 32) return;
        if (!_aidReceipts.TryGetValue(id, out var receipt)) _aidReceipts[id] = receipt = new AidReceipt();
        var result = receipt.Answer(update.Sequence, () => ApplyAid(update));
        Send(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.CoopAid, TargetId = id, Part = (ushort) result, Key = update.Key,
            Scene = update.Scene, Sequence = update.Sequence, PartnerKey = update.PartnerKey
        });
    }

    private bool ApplyAid(CoopSaveUpdate update) {
        if (!AidEnabled || !AidReceipt.Fresh(_aidToken, update.PartnerKey, update.PlayTime, Time.unscaledTime) ||
            update.Scene != SceneUtil.GetCurrentSceneName() || !ActionPeer(update.PlayerId, out var sender)) return false;
        var hero = HeroController.instance;
        var data = PlayerData.instance;
        if (!PlayingActions(hero) || data.IsAnyCursed ||
            ((Vector2) (sender.transform.position - hero.transform.position)).sqrMagnitude > CoopTarget.Reach * CoopTarget.Reach)
            return false;
        var recovery = AidReceipt.Recovery(data.health, data.CurrentMaxHealth);
        if (recovery == 0) return false;
        var before = data.health;
        hero.AddHealth(recovery);
        if (data.health <= before) return false;
        _vitalsNext = 0f;
        hero.transform.Find("Bind Effects/Pt Heal")?.GetComponent<ParticleSystem>()?.Play();
        return true;
    }

    private static void RefundAid(AidCast cast) {
        var cost = cast.Payment.Cancel();
        if (cost > 0 && ReferenceEquals(cast.Owner, PlayerData.instance) &&
            HeroController.SilentInstance is { } hero && !hero.cState.dead) {
            hero.AddSilk(cost, true);
        }
    }

    private void TickAid(HeroController hero, float now) {
        if (_aidCast is { } cast) {
            if (cast.Bind.GameObject != hero.gameObject || cast.Bind.ActiveStateName == "Idle") {
                _aidCast = null;
            } else if (!cast.Payment.Cancelled && (!AidCandidate(cast.Target, hero, out _) ||
                       _vitals[cast.Target].AidToken != cast.Token)) {
                RefundAid(cast);
            }
        }
        if (_sentAid is { } sent && now - sent.SentAt > 3f) SendAid(sent);
    }

    private void ForgetCoopPartner(ushort id) {
        _aidReceipts.Remove(id);
        if (_aidCast?.Target == id) RefundAid(_aidCast);
        if (_sentAid?.Target == id) {
            RefundAid(_sentAid);
            _sentAid = null;
        }
    }

    private void InvalidateAid(bool endSession = false) {
        if (_aidCast != null && !_netClient.UpdateManager.RestoringQuickWorld) RefundAid(_aidCast);
        if (_netClient.UpdateManager.RestoringQuickWorld) _aidCast = null;
        if (endSession || !_netClient.IsConnected || _sessionSlot <= 0 || _actionCheck != _checkKey ||
            _netClient.UpdateManager.RestoringQuickWorld) {
            if (_sentAid != null && !_netClient.UpdateManager.RestoringQuickWorld) RefundAid(_sentAid);
            _sentAid = null;
            _aidReceipts.Clear();
        }
    }
}
