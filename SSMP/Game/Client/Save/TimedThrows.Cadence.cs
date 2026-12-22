using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal static partial class TimedThrows {
    /// <summary>
    /// The runs of those actions that roll from a seed, by action.
    /// </summary>
    private static readonly ConditionalWeakTable<FsmStateAction, Run> Runs = new();

    /// <summary>
    /// The action whose update runs now, whose rolls and spawns belong to its run.
    /// </summary>
    private static FsmStateAction? _action;

    /// <summary>
    /// Hook for the update of an action that throws on a clock, which has its rolls and spawns go to its run.
    /// </summary>
    private static void OnUpdate(Action<FsmStateAction> orig, FsmStateAction self) {
        GiveRun(self)?.Prepare(self, Time.deltaTime);
        var last = _action;
        _action = self;
        try {
            orig(self);
        } finally {
            _action = last;
        }
    }

    /// <summary>
    /// Gives an action of something that rolls the same in every game a run of its own for each visit of its state, as
    /// it first updates in it, which rolls from a seed that every game makes alike (see SharedDice.NextSeedByName and
    /// SharedDice.NextOwnRunSeed). Each game threw the rocks that the fields of the boss at the end of the second act
    /// let fall with its own dice, and they came down up to 30 units apart in the two games (the user's log of 11-21,
    /// 21:51:23 to 21:51:34).
    /// </summary>
    private static Run? GiveRun(FsmStateAction action) {
        var visit = action.State.RealStartTime;
        if (Runs.TryGetValue(action, out var previous)) {
            if (previous.Visit.Equals(visit)) return previous;
            Runs.Remove(action);
        }

        Run run;
        if (SharedDice.NextSeedByName(action) is { } seed) {
            run = new Run(seed, null, visit);
        } else if (SharedDice.NextOwnRunSeed(action) is { } ownSeed) {
            var creature = Entity.OwnCreatures.Owning(action.Fsm!.GameObject);
            var names = new ThrownThings.Series(
                "o." + ownSeed.ToString("x8", CultureInfo.InvariantCulture),
                creature != null ? GamePatcher.TargetOf(creature) : null
            );
            run = new Run(ownSeed, names, visit);
        } else {
            return null;
        }

        run.StartClock(action, previous);
        Runs.Add(action, run);
        return run;
    }

    private sealed partial class Run {
        private const double BoundaryTolerance = 0.000001;
        private float _period;
        private float _duration;
        private float _waited;
        private double _age;
        private double _next;
        private double _carryAfterWait;
        private int _batchesLeft;

        public void StartClock(FsmStateAction action, Run? previous) {
            var (frequency, delay, source) = action switch {
                FlingObjectsFromGlobalPoolTime a => (a.frequency, a.startDelay, a.gameObject),
                FlingObjectsFromGlobalPoolVelTime a => (a.frequency, a.startDelay, a.gameObject),
                SpawnObjectFromGlobalPoolOverTimeV2 a => (a.frequency, null, a.gameObject),
                _ => (null, null, null)
            };
            if (frequency is not { UseVariable: false, Value: > 0f } || !string.IsNullOrEmpty(frequency.Name) ||
                delay is { UseVariable: true } or { Name.Length: > 0 } ||
                action.State is not { IsInitialized: true, IsSequence: false, ActionsLoaded: true } state) return;

            Wait? end = null;
            foreach (var other in state.Actions) {
                if (other is not Wait { Enabled: true } wait) continue;
                if (end != null || wait.realTime || wait.time is not { UseVariable: false, Value: > 0f } ||
                    !string.IsNullOrEmpty(wait.time.Name)) return;
                end = wait;
            }
            if (end?.finishEvent is not { Name.Length: > 0 } finish || !ExitsOn(state, finish) ||
                source?.Value is not { } prefab || prefab == null ||
                prefab.GetComponentInChildren<DamageHero>(true) == null) return;

            _period = frequency.Value;
            _duration = end.time.Value;
            var initial = System.Math.Max(0d, delay?.Value ?? 0f);
            var carry = previous != null && previous._period == _period &&
                        (previous._waited >= previous._duration || previous._batchesLeft == 0)
                ? previous._carryAfterWait : 0d;
            _next = initial + _period - carry;
            var window = carry + System.Math.Max(0d, _duration - initial);
            var batches = (int) System.Math.Floor((window + BoundaryTolerance) / _period);
            _batchesLeft = System.Math.Max(1, batches);
            var residue = window - batches * (double) _period;
            _carryAfterWait = residue > BoundaryTolerance ? residue : 0d;
        }

        private static bool ExitsOn(FsmState state, FsmEvent finish) {
            foreach (var way in state.Transitions) {
                if (way.EventName == finish.Name && !string.IsNullOrEmpty(way.ToState) && way.ToState != state.Name) {
                    return true;
                }
            }
            return false;
        }

        public void Prepare(FsmStateAction action, float delta) {
            if (_period <= 0) return;

            _waited += delta;
            _age = _waited >= _duration ? _duration : System.Math.Min(_duration, _age + delta);
            var due = delta > 0 && _batchesLeft > 0 && _age + BoundaryTolerance >= _next;
            if (due) {
                _batchesLeft--;
                _next = (delta >= _period ? _age : _next) + _period;
            }

            var timer = due ? _period : -delta;
            switch (action) {
                case FlingObjectsFromGlobalPoolTime a:
                    if (due) a.delayTimer = 0;
                    a.timer = timer;
                    break;
                case FlingObjectsFromGlobalPoolVelTime a:
                    if (due) a.delayTimer = 0;
                    a.timer = timer;
                    break;
                case SpawnObjectFromGlobalPoolOverTimeV2 a:
                    a.timer = timer;
                    break;
            }
        }
    }
}
