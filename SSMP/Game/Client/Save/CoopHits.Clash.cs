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

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopHits {
    internal Action<DamageHero>? SuccessfulGuard { get; set; }
    internal Action<DamageHero>? SuccessfulStitch { get; set; }
    private readonly CoopAttackCheck _attackCheck;
    private const string CreatureMoment = "creature-hitstop";
    private readonly Dictionary<GameObject, CreatureHold> _clashHolds = new();
    private readonly List<GameObject> _holdTargets = new();
    private uint _clashSequence;
    private static GameObject? _parryAttack;
    private static GameObject? _grabbedBy;
    private static int _grabFrame = -1;
    private bool _grabWonClash;
    private DamageHero? _heroContact;
    private int _heroContactFrame = -1;
    private (GameObject? Owner, uint Id, FreezeMomentTypes Type)? _localMoment;

    private bool KeepsClashLocal => _localClashHitstop() && HasMembers;

    internal static void NoteLocalGrab(GameObject owner, GameObject player) {
        if (HeroController.SilentInstance is { } hero && player == hero.gameObject) {
            _grabbedBy = OwnCreatures.Owning(owner);
            _grabFrame = Time.frameCount;
        }
    }

    private void PlayLocalHitstop(Action<global::GameManager, FreezeMomentTypes, Action?> orig,
        global::GameManager game, FreezeMomentTypes type, Action? onFinish) {
        var source = _clashAttack != null ? _clashAttack.gameObject : _parryAttack;
        var owner = source != null ? OwnCreatures.Owning(source) : null;
        if (source != null && owner != null && !source.transform.IsChildOf(owner.transform)) {
            owner = null;
        }
        var previous = _localMoment;
        var previousHalf = _halveNextFreezeMoment;
        _halveNextFreezeMoment = true;
        _localMoment = (owner, ++_clashSequence, type);
        try {
            orig(game, type, onFinish);
        } finally {
            _halveNextFreezeMoment = previousHalf;
            _localMoment = previous;
        }
    }

    private void SendCreatureHitstop((GameObject? Owner, uint Id, FreezeMomentTypes Type) moment,
        float down, float wait, float up, float speed) {
        var ms = CreatureHitstopTiming.LostMilliseconds(down, wait, up, speed);
        var owner = moment.Owner;
        var scene = SceneManager.GetActiveScene().name;
        var path = owner != null ? owner.name : "-";
        var control = owner != null ? PlayMakerFSM.FindFsmOnGameObject(owner, "Control") : null;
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
                Index = (byte) moment.Type, Strike = moment.Id, Took = ms, Tag = StateKey(owner, state), Hit = timing,
                Sets = owner.TryGetComponent<HealthManager>(out var health) ? OwnLosses.SetsOf(health) : (ushort) 0
            });
        }
        Diag.Log($"[CombatFlow] clash-local scene='{scene}' target='{path}' state='{state}' id={moment.Id} "
                 + $"type={moment.Type} lostMs={ms} sent={sent} hero='{Diag.HeroClip()}'");
    }

    private static string StateKey(GameObject owner, string state) {
        return $"{OwnCreatures.VisitOf?.Invoke(owner)}:{state}";
    }

    private sealed class CreatureHold(PlayMakerFSM control, float until, CoopHitUpdate update) {
        public readonly ushort Player = update.PlayerId;
        public readonly uint Id = update.Strike;
        public readonly string Scene = update.Scene;
        public readonly string Path = update.Path;
        public float StartedHold;
        public readonly PlayMakerFSM Control = control;
        public readonly FsmState State = control.Fsm.ActiveState;
        public readonly float Started = control.Fsm.ActiveState.RealStartTime;
        public float Until = until;
        public Still? Still;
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
            ? PlayMakerFSM.FindFsmOnGameObject(target, "Control") : null;
        var apply = control != null && control.Fsm.ActiveState != null && StateKey(target!, control.ActiveStateName) == update.Tag &&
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

    private void ClearCreatureHitstops() {
        var holds = new List<CreatureHold>(_clashHolds.Values);
        _clashHolds.Clear();
        foreach (var hold in holds) {
            ReleaseCreatureHold(hold);
        }
        _holdTargets.Clear();
        _lastClashes.Clear();
        _heroContact = null;
        _heroContactFrame = -1;
        _grabbedBy = null;
        _grabFrame = -1;
    }

    private static bool _measuringHealth;

    private static void OnEncounterHealth(Action<PlayerData, int, bool, bool> orig, PlayerData self, int amount,
        bool damagedBlue, bool allowFracturedMaskBreak) {
        if (!EncounterDps.Active || _measuringHealth || amount <= 0 || self != PlayerData.instance) {
            orig(self, amount, damagedBlue, allowFracturedMaskBreak);
            return;
        }

        var before = self.health + self.healthBlue;
        _measuringHealth = true;
        try {
            orig(self, amount, damagedBlue, allowFracturedMaskBreak);
        } finally {
            _measuringHealth = false;
        }

        if (self.health + self.healthBlue < before) EncounterDps.Hit();
    }

    private static void OnCheckParry(
        Action<HeroController, DamageHero?> orig,
        HeroController self,
        DamageHero? attack
    ) {
        var previous = _parryAttack;
        _parryAttack = attack != null ? attack.gameObject : null;
        try {
            orig(self, attack);
        } finally {
            _parryAttack = previous;
        }
    }

    private static void OnHeroTakeDamage(
        Action<HeroController, GameObject, CollisionSide, int, HazardType, DamagePropertyFlags, bool> orig,
        HeroController self,
        GameObject go,
        CollisionSide damageSide,
        int damageAmount,
        HazardType hazardType,
        DamagePropertyFlags damagePropertyFlags,
        bool playWoundAudio
    ) {
        var previous = _parryAttack;
        _parryAttack = go;
        try {
            orig(self, go, damageSide, damageAmount, hazardType, damagePropertyFlags, playWoundAudio);
        } finally {
            _parryAttack = previous;
        }
    }

    private sealed class Still {
        private readonly List<Fsm> _machines = [];

        private readonly List<Behaviour> _runners = [];

        private readonly List<(tk2dSpriteAnimator Animator, tk2dSpriteAnimationClip Clip)> _clips = [];

        private readonly List<(Rigidbody2D Body, Vector2 Speed, float Turn, RigidbodyConstraints2D Held)> _bodies = [];

        public static bool HasTween(GameObject creature) {
            return Array.Exists(creature.GetComponentsInChildren<iTween>(), tween => tween.enabled && IsOf(tween, creature));
        }

        public Still(GameObject creature) {
            if (creature == null) {
                return;
            }

            foreach (var machine in creature.GetComponentsInChildren<PlayMakerFSM>()) {
                if (IsOf(machine, creature) && !machine.Fsm.ManualUpdate) {
                    machine.Fsm.ManualUpdate = true;
                    _machines.Add(machine.Fsm);
                }
            }

            foreach (var runner in creature.GetComponentsInChildren<PlayMakerFixedUpdate>()) {
                Hold(runner, creature);
            }

            foreach (var runner in creature.GetComponentsInChildren<PlayMakerLateUpdate>()) {
                Hold(runner, creature);
            }

            foreach (var clip in creature.GetComponentsInChildren<tk2dSpriteAnimator>()) {
                if (IsOf(clip, creature) && clip.Playing && !clip.Paused) {
                    clip.Pause();
                    _clips.Add((clip, clip.CurrentClip));
                }
            }

            foreach (var body in creature.GetComponentsInChildren<Rigidbody2D>()) {
                if (IsOf(body, creature)) {
                    _bodies.Add((body, body.linearVelocity, body.angularVelocity, body.constraints));
                    body.constraints = RigidbodyConstraints2D.FreezeAll;
                    body.linearVelocity = Vector2.zero;
                    body.angularVelocity = 0f;
                }
            }
        }

        private void Hold(Behaviour runner, GameObject creature) {
            if (IsOf(runner, creature) && runner.enabled) {
                runner.enabled = false;
                _runners.Add(runner);
            }
        }

        private static bool IsOf(Component thing, GameObject creature) {
            for (var at = thing.transform; at.gameObject != creature; at = at.parent) {
                if (OwnCreatures.Has(at.gameObject) || PlayerTargetRegistry.IsHeroLikeObject(at.gameObject)) {
                    return false;
                }
            }

            return true;
        }

        public void LetGo() {
            foreach (var machine in _machines) {
                if (machine.ManualUpdate) {
                    machine.ManualUpdate = false;
                }
            }

            foreach (var runner in _runners) {
                if (runner != null) {
                    runner.enabled = true;
                }
            }

            foreach (var (animator, clip) in _clips) {
                if (animator != null && animator.Paused && animator.CurrentClip == clip) {
                    animator.Resume();
                }
            }

            foreach (var (body, speed, turn, held) in _bodies) {
                if (body != null && body.constraints == RigidbodyConstraints2D.FreezeAll) {
                    body.constraints = held;
                    if (body.linearVelocity == Vector2.zero) {
                        body.linearVelocity = speed;
                    }
                    if (body.angularVelocity == 0f) {
                        body.angularVelocity = turn;
                    }
                }
            }
        }
    }
}
