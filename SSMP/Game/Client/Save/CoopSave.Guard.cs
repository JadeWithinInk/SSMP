using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using GlobalEnums;
using HutongGames.PlayMaker;
using MonoMod.RuntimeDetour;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    private readonly record struct GuardStep(FsmState State, float Started, int Number, uint Leader, bool Local);
    private sealed class Activation {
        internal float Previous = -1f;
        internal float Started = -1f;
        internal int Frame = -1;
    }

    internal CoopAttackCheck GuardClock { private get; set; } = null!;
    private readonly SharedGuard _guards = new();
    private readonly Dictionary<Fsm, GuardStep> _guardSteps = [];
    private readonly ConditionalWeakTable<DamageHero, Activation> _activations = new();
    private Hook? _guardActivationHook;
    private ulong _guardSerial;
    private bool _guardError;
    private float _guardSince;

    private void OnGuardActivation(Action<DamageHero> orig, DamageHero self) {
        try {
            if (_actionCheck != 0 && ActionSettings() is { CoopActions: true, CoopGuard: true, IsPvpEnabled: false }) {
                var activation = _activations.GetValue(self, static _ => new Activation());
                activation.Previous = activation.Started;
                activation.Started = FsmTime.RealtimeSinceStartup;
                activation.Frame = Time.frameCount;
            } else {
                _activations.Remove(self);
            }
        } catch (Exception error) {
            GuardFailure(error);
        }
        orig(self);
    }

    private void ClearGuards() {
        _guardSince = Time.unscaledTime;
        _guards.Clear();
        _guardSteps.Clear();
    }

    private bool GuardReady => _guardActivationHook != null && _actionCheck != 0 && _checkKey == _actionCheck &&
        ClientManager.RoomsEntered == _actionRoom && _visit > 0 && InActionSession && PlayingActions(HeroController.instance) &&
        ActionSettings() is { CoopActions: true, CoopGuard: true, IsPvpEnabled: false };

    private void RememberGuardStep(Fsm fsm, FsmState state, CoopSaveUpdate? step, bool local) {
        if (fsm.Name != "Control" || step is not { PartCount: 0, FlagValues.Count: 1 } ||
            fsm.ActiveState != state || state.Name != step.StateName || _actionCheck == 0 || step.Scene != _visitRoom ||
            ActionSettings() is not { CoopActions: true, CoopGuard: true, IsPvpEnabled: false }) return;
        var run = local ? GuardClock.RunId : GuardClock.GuardRunOf(step.PlayerId);
        if (run != 0) _guardSteps[fsm] = new GuardStep(state, state.RealStartTime, step.FlagValues[0], run, local);
    }

    private bool IdentifyAttack(GameObject source, out GuardAttack attack, out float age) {
        attack = default;
        age = 0f;
        if (source == null || !source.TryGetComponent<DamageHero>(out var damage) || !damage.isActiveAndEnabled ||
            damage.hazardType != HazardType.ENEMY || damage.damageDealt <= 0 ||
            !_activations.TryGetValue(damage, out var activation) || source.GetComponents<DamageHero>().Length != 1) return false;
        age = FsmTime.RealtimeSinceStartup - activation.Started;
        if (ThrownThings.TryGetMark(source, out var mark)) {
            var path = ThrownThings.PathOf(source);
            if (path == null || ThrownThings.Find(path) != source || activation.Frame != mark.NamedIn) return false;
            attack = new GuardAttack(path, _visit, "", 0, 0, 0, damage.damageDealt, (int) damage.hazardType);
        } else {
            var owner = OwnCreatures.Owning(source);
            if (owner == null || owner == source || !source.transform.IsChildOf(owner.transform) ||
                !damage.canClashTink || !owner.TryGetComponent<HealthManager>(out var health) || health.isDead ||
                PlayMakerFSM.FindFsmOnGameObject(owner, "Control") is not { } machine ||
                !_guardSteps.TryGetValue(machine.Fsm, out var step) || step.State != machine.Fsm.ActiveState ||
                step.State.RealStartTime != step.Started || step.Local != (IsSceneHost?.Invoke() == true) ||
                activation.Started < step.Started || activation.Previous >= step.Started ||
                OwnCreatures.PathOf(source) is not { } address || address.Scene != _visitRoom ||
                OwnCreatures.FindPath(address.Scene, address.Path) != source) return false;
            attack = new GuardAttack(address.Path, _visit, step.State.Name, step.Number, step.Leader,
                OwnLosses.SetsOf(health), damage.damageDealt, (int) damage.hazardType);
        }
        return attack.Valid;
    }

    private bool GuardNearby(ushort id) {
        if (!ActionPeer(id, out var player)) return false;
        var hero = HeroController.instance;
        var delta = (Vector2) (player.transform.position - hero.transform.position);
        return delta.sqrMagnitude <= SharedGuard.Radius * SharedGuard.Radius &&
            ClearPairLine(hero, player.transform.position);
    }

    internal void TellGuard(GameObject source) {
        try {
            if (!GuardReady || !IdentifyAttack(source, out var hit, out var age)) return;
            var serial = ++_guardSerial;
            foreach (var id in _checkedMembers) {
                if (!GuardNearby(id)) continue;
                Send(new CoopSaveUpdate {
                    Kind = CoopSaveUpdateKind.CoopGuard, TargetId = id, Key = _checkKey, Scene = _visitRoom,
                    Sequence = serial, PlayTime = Time.unscaledTime, ObjectPath = hit.Path, StateName = hit.State,
                    Part = hit.Life, Values = [age], Amounts = [unchecked((int) GuardClock.RunId), hit.Visit, hit.Step,
                        unchecked((int) hit.Leader), hit.Damage, hit.Hazard]
                });
            }
        } catch (Exception error) {
            GuardFailure(error);
        }
    }

    private void ReceiveGuard(CoopSaveUpdate update) {
        try {
            if (!GuardReady || update.Key != _checkKey || update.Scene != _visitRoom ||
                update.Amounts is not [var clock, var visit, var step, var leader, var damage, var hazard] ||
                visit != _visit || update.Values is not [var age] || hazard != (int) HazardType.ENEMY ||
                !GuardNearby(update.PlayerId)) return;
            var hit = new GuardAttack(update.ObjectPath, visit, update.StateName, step, unchecked((uint) leader),
                update.Part, damage, hazard);
            var run = unchecked((uint) clock);
            var offset = GuardClock.ClashClockOffset(update.PlayerId, run);
            if (offset == null || update.PlayTime + offset.Value < _guardSince) return;
            _guards.Receive(hit, update.PlayerId, run, update.Sequence, update.PlayTime, offset, age, Time.unscaledTime);
        } catch (Exception error) {
            GuardFailure(error);
        }
    }

    private bool TryGuardDamage(HeroController hero, GameObject source, int amount, HazardType hazard) {
        try {
            if (!_guards.Pending || hazard != HazardType.ENEMY || amount <= 0 || hero.cState.parrying || hero.cState.invulnerable ||
                hero != HeroController.SilentInstance || !GuardReady || !IdentifyAttack(source, out var hit, out var age) ||
                hit.Damage != amount || !_guards.Consume(hit, age, Time.unscaledTime, GuardNearby)) return false;
            ShowRescueBurst(hero.transform.position);
            return true;
        } catch (Exception error) {
            GuardFailure(error);
            return false;
        }
    }

    private void GuardFailure(Exception error) {
        _guards.Clear();
        if (_guardError) return;
        _guardError = true;
        Logger.Warn($"Shared guard skipped: {error}");
    }
}
