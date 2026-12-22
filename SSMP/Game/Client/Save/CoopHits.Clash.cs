using System;
using System.Collections.Generic;
using GlobalEnums;
using SSMP.Game.Client.Entity;
using UnityEngine;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopHits {
    internal Action<DamageHero>? SuccessfulGuard { get; set; }
    private readonly CoopAttackCheck _attackCheck;
    private static GameObject? _grabbedBy;
    private static int _grabFrame = -1;
    private bool _grabWonClash;
    private DamageHero? _heroContact;
    private int _heroContactFrame = -1;

    private bool KeepsClashLocal => _localClashHitstop() && HasMembers;

    internal static void NoteLocalGrab(GameObject owner, GameObject player) {
        if (HeroController.SilentInstance is { } hero && player == hero.gameObject) {
            _grabbedBy = OwnCreatures.Owning(owner);
            _grabFrame = Time.frameCount;
        }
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
