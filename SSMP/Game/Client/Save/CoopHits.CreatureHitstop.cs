using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using GlobalEnums;
using HutongGames.PlayMaker;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using UnityEngine.SceneManagement;
using Diag = SSMP.Logging.Diag;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopHits {
    private const string CreatureMoment = "creature-hitstop";
    private readonly Dictionary<GameObject, CreatureHold> _clashHolds = new();
    private readonly List<GameObject> _holdTargets = new();

    private void ApplyLocalHitstop(ref float rampDownTime, ref float waitTime, ref float rampUpTime, float targetSpeed) {
        if (_halveNextFreezeMoment) {
            _halveNextFreezeMoment = false;
            rampDownTime /= 2f;
            waitTime /= 2f;
            rampUpTime /= 2f;
        }

        if (_localMoment is { } moment) {
            _localMoment = null;
            SendCreatureHitstop(moment, rampDownTime, waitTime, rampUpTime, targetSpeed);
        }
    }

    private void SendCreatureHitstop((GameObject? Owner, uint Id, FreezeMomentTypes Type) moment,
        float down, float wait, float up, float speed) {
        var ms = CreatureHitstopTiming.LostMilliseconds(down, wait, up, speed);
        var owner = moment.Owner;
        var scene = SceneManager.GetActiveScene().name;
        var path = owner != null ? owner.name : "-";
        var control = owner != null ? AttackControl(owner) : null;
        var active = control != null ? control.Fsm.ActiveState : null;
        var state = active?.Name ?? "";
        var sent = false;
        if (ms > 0 && active != null && state.Length > 0 && owner != null && TryGetPlace(owner, out scene, out path)) {
            var timing = new byte[12];
            BinaryPrimitives.WriteUInt32LittleEndian(timing, _attackCheck.RunId);
            BinaryPrimitives.WriteInt32LittleEndian(timing.AsSpan(4), BitConverter.SingleToInt32Bits(Time.unscaledTime));
            var phaseAge = FsmTime.RealtimeSinceStartup - active.RealStartTime;
            BinaryPrimitives.WriteInt32LittleEndian(timing.AsSpan(8), BitConverter.SingleToInt32Bits(phaseAge));
            sent = SendToRoomMembers(new CoopHitUpdate {
                Kind = CoopHitKind.Freeze, Scene = scene, Path = path, Responder = CreatureMoment,
                Index = (byte) moment.Type, Strike = moment.Id, Took = ms, Tag = StateKey(owner, control!), Hit = timing,
                Sets = owner.TryGetComponent<HealthManager>(out var health) ? OwnLosses.SetsOf(health) : (ushort) 0
            });
        }
        Diag.Log($"[CombatFlow] clash-local scene='{scene}' target='{path}' state='{state}' id={moment.Id} "
                 + $"type={moment.Type} lostMs={ms} sent={sent} hero='{Diag.HeroClip()}'");
    }

    private static PlayMakerFSM? AttackControl(GameObject owner) {
        var control = PlayMakerFSM.FindFsmOnGameObject(owner, "Control");
        if (control == null || control.ActiveStateName != "In Water") return control;
        var water = PlayMakerFSM.FindFsmOnGameObject(owner, "Water Control");
        return water == null ? control : water.isActiveAndEnabled ? water : null;
    }

    private static string StateKey(GameObject owner, PlayMakerFSM control) {
        var visit = OwnCreatures.VisitOf?.Invoke(owner);
        return control.FsmName == "Control"
            ? $"{visit}:{control.ActiveStateName}"
            : $"{visit}:{control.FsmName}:{control.ActiveStateName}";
    }

    private sealed class CreatureHold(PlayMakerFSM control, float until, CoopHitUpdate update) {
        public readonly ushort Player = update.PlayerId;
        public readonly uint Id = update.Strike;
        public readonly string Scene = update.Scene;
        public readonly string Path = update.Path;
        public float StartedHold;
        public readonly PlayMakerFSM Control = control;
        public readonly FsmState State = control.Fsm.ActiveState!;
        public readonly float Started = control.Fsm.ActiveState!.RealStartTime;
        public float Until = until;
        public Still? Still;
    }

    /// <summary>
    /// Stands this game still for a clash or a parry of the player of another member in this room as their game stood
    /// still for it (see <see cref="TellFreeze"/>), from when the word comes, for as long as there.
    /// </summary>
    private void FreezeAsTold(CoopHitUpdate update) {
        var type = (FreezeMomentTypes) update.Index;
        if (update.Scene != SceneManager.GetActiveScene().name || !Enum.IsDefined(typeof(FreezeMomentTypes), type)) {
            return;
        }

        if (update.Responder == CreatureMoment) {
            if (_localClashHitstop()) {
                ReceiveCreatureHitstop(update);
            }
            return;
        }

        if (_localClashHitstop()) {
            Diag.Log($"freeze from player {update.PlayerId}'s {update.Responder} left out: {type}");
            return;
        }

        Logger.Info(
            $"[Strikes] {update.Scene}: the {update.Responder} of player {update.PlayerId} stands this game still " +
            $"too ({type})"
        );
        Diag.Log($"freeze from player {update.PlayerId}'s {update.Responder}: {type} hero='{Diag.HeroClip()}'");
        global::GameManager.instance.FreezeMoment(type, null);
    }

    private void ReceiveCreatureHitstop(CoopHitUpdate update) {
        if (!CreatureHitstopTiming.IsValid(update.Took) || update.Strike == 0 || update.Hit.Length != 12) {
            return;
        }
        var run = BinaryPrimitives.ReadUInt32LittleEndian(update.Hit);
        var offset = _attackCheck.ClashClockOffset(update.PlayerId, run);
        if (offset.HasValue && !IsMemberClashNew(update, run)) {
            return;
        }
        var sentAt = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(update.Hit.AsSpan(4)));
        var phaseAge = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(update.Hit.AsSpan(8)));
        var age = offset.HasValue ? Time.unscaledTime - (sentAt + offset.Value) : float.NaN;
        var target = FindPlace(update);
        var control = target != null && target.activeInHierarchy && OwnCreatures.Has(target)
            ? AttackControl(target) : null;
        var apply = control != null && control.Fsm.ActiveState != null && StateKey(target!, control) == update.Tag &&
                    (!target!.TryGetComponent<HealthManager>(out var health) || !health.isDead && OwnLosses.SetsOf(health) == update.Sets);
        var localState = control != null ? control.Fsm.ActiveState : null;
        var localPhaseAge = localState != null ? FsmTime.RealtimeSinceStartup - localState.RealStartTime : -1f;
        var remaining = CreatureHitstopTiming.Remaining(update.Took, age, phaseAge, localPhaseAge);
        var ownsTween = apply && remaining > 0f && Still.HasTween(target!);
        apply &= remaining > 0f && !ownsTween;
        if (apply) {
            var until = Time.unscaledTime + remaining;
            if (_clashHolds.TryGetValue(target!, out var hold) && localState != null && hold.State == localState &&
                hold.Started == localState.RealStartTime) {
                hold.Until = Mathf.Max(hold.Until, until);
            } else {
                if (hold != null) {
                    _clashHolds.Remove(target!);
                    ReleaseCreatureHold(hold);
                }
                _clashHolds[target!] = new CreatureHold(control!, until, update);
            }
        }
        Diag.Log($"[CombatFlow] clash-peer scene='{update.Scene}' target='{update.Path}' id={update.Strike} "
                 + $"from={update.PlayerId} state='{update.Tag}' current='{control?.ActiveStateName}' "
                 + $"lostMs={update.Took} age={age:F3} remaining={remaining:F3} tween={ownsTween} apply={apply}");
    }

    private readonly Dictionary<ushort, (uint Run, uint Sequence)> _lastClashes = new();

    private bool IsMemberClashNew(CoopHitUpdate update, uint run) {
        if (_lastClashes.TryGetValue(update.PlayerId, out var last) && last.Run == run &&
            unchecked((int) (update.Strike - last.Sequence)) <= 0) {
            return false;
        }
        _lastClashes[update.PlayerId] = (run, update.Strike);
        return true;
    }

    private void ReleaseBeforeCreatureStep(Fsm machine) {
        if (_clashHolds.Count == 0 || machine.GameObject == null ||
            OwnCreatures.Owning(machine.GameObject) is not { } owner || !_clashHolds.Remove(owner, out var hold)) {
            return;
        }

        ReleaseCreatureHold(hold);
    }

    private void UpdateCreatureHitstops() {
        if (_clashHolds.Count == 0) {
            return;
        }
        _holdTargets.Clear();
        _holdTargets.AddRange(_clashHolds.Keys);
        foreach (var creature in _holdTargets) {
            if (!_clashHolds.TryGetValue(creature, out var hold)) {
                continue;
            }
            if (creature == null || !creature.activeInHierarchy || !KeepsClashLocal ||
                creature.scene != SceneManager.GetActiveScene() || Time.unscaledTime >= hold.Until ||
                hold.Control == null || hold.Control.Fsm.ActiveState != hold.State ||
                hold.State.RealStartTime != hold.Started || hold.Still == null && Still.HasTween(creature)) {
                _clashHolds.Remove(creature!);
                ReleaseCreatureHold(hold);
                continue;
            }
            if (hold.Still == null) {
                hold.Still = new Still(creature);
                hold.StartedHold = Time.unscaledTime;
                if (!_clashHolds.ContainsKey(creature)) {
                    hold.Still.LetGo();
                }
            }
        }
    }

    private static void ReleaseCreatureHold(CreatureHold hold) {
        var elapsed = hold.Still == null ? 0f : Time.unscaledTime - hold.StartedHold;
        hold.Still?.LetGo();
        Diag.Log($"[CombatFlow] clash-peer-end scene='{hold.Scene}' target='{hold.Path}' from={hold.Player} "
                 + $"id={hold.Id} heldMs={elapsed * 1000f:F0}");
    }
}
