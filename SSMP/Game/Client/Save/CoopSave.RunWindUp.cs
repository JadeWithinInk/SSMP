using System;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

// SSMP.Fsm hides the Fsm type of PlayMaker in this namespace
using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    private void CatchUpBehind(Fsm fsm, CoopSaveUpdate step, ClientPlayerData? sender = null) {
        if (step.PartCount != 0 || fsm.ActiveState is not { } state || step.PartnerKey != state.Name ||
            _ownWays.Contains(fsm) || _ledMoves.ContainsKey(fsm) || PlaysOwnMove(fsm)) return;

        if (!CreatureMotion.IsStand(state.Name) && !(state.Name == "Turn" && IsAttackWindUp(step.StateName))) {
            if (sender != null && IsAttackWindUp(step.StateName)) EndRunAtWindUp(fsm, state, sender, step);
            return;
        }
        if (!StandsStill(fsm) || OwnWayOut(state, step.StateName) is not { } way ||
            way is not (Wait or WaitRandom or RandomWait) || Progress(way) is not { } progress ||
            progress.Played >= progress.Length) {
            return;
        }

        foreach (var action in state.Actions) {
            if (action != way && action.Enabled && !action.Finished) {
                return;
            }
        }
        if (state.Name == "Turn") {
            var animator = fsm.GameObject.GetComponentInChildren<tk2dSpriteAnimator>();
            if (ClipProgress(animator) is { } clip && clip.Played < clip.Length) {
                return;
            }
        }

        EndWait(way);
        Logger.Info(
            $"[CombatFlow] idle-release scene='{step.Scene}' object='{step.ObjectPath}' fsm='{fsm.Name}' " +
            $"from='{state.Name}' into='{step.StateName}' step={StepNumber(step)} " +
            $"saved={progress.Length - progress.Played:F3} queue={Time.unscaledTime - step.CameAt:F3}"
        );
    }

    private void EndRunAtWindUp(Fsm fsm, FsmState state, ClientPlayerData sender, CoopSaveUpdate step) {
        if (step.Sequence != 0 || step.Key != 0 || step.Names.Count != 0 || step.Values.Count < 10 ||
            Time.timeScale <= 0 || !fsm.Active || fsm.IsSwitchingState || fsm.FsmComponent == null ||
            !fsm.FsmComponent.isActiveAndEnabled || OwnCreatures.SceneRole?.Invoke() != false ||
            _heldOwnSteps.ContainsKey(fsm) || !fsm.GameObject.TryGetComponent<Rigidbody2D>(out var body)) return;

        var position = body.position;
        var speed = body.linearVelocity;
        var dx = position.x - step.Values[0];
        if (!float.IsFinite(speed.x) || !float.IsFinite(step.Values[5]) ||
            !(System.Math.Abs(position.y - step.Values[1]) <= .2f && System.Math.Abs(dx) <= OwnCreatureNear &&
              System.Math.Abs(speed.y) <= .2f && System.Math.Abs(step.Values[6]) <= .2f &&
              speed.x * step.Values[5] > 0f && dx * speed.x >= 0f)) return;

        var target = ThrownThings.FigureOf?.Invoke(step.Part, sender.Id, step.TargetId);
        if (target == null) return;
        var way = RunStopEvent(fsm, state, step.StateName, target);
        if (way == null || !EndsRun(fsm, way.Name) || WaitsForSiblingStep(fsm, sender, step) ||
            target != AimedAtHere(fsm.GameObject) ||
            !SharedDice.SameRollsOf(fsm, SharedDice.RollCounts(fsm.GameObject), step.Amounts)) return;
        Stop(fsm, way);
        TraceRunStop(fsm, step, position.x, speed.x);

        static void Stop(Fsm machine, FsmEvent exit) => machine.DoAsItRuns(() => machine.Event(exit));
    }

    private static FsmEvent? RunStopEvent(Fsm fsm, FsmState state, string next, GameObject target) {
        if (!state.IsInitialized || !state.ActionsLoaded || fsm.GetState(next) is not {
            IsInitialized: true, ActionsLoaded: true, Transitions: [var done]
        } windUp) return null;
        FsmEvent? stop = null;
        foreach (var way in state.Transitions) {
            if (way.ToState != next) continue;
            if (stop != null) return null;
            stop = way.FsmEvent;
        }
        if (stop is not { Name.Length: > 0 }) return null;
        foreach (var local in state.Transitions) {
            if (local.EventName == stop.Name && local.ToState != next) return null;
        }
        foreach (var global in fsm.GlobalTransitions) {
            if (global.EventName == stop.Name) return null;
        }

        var running = false;
        string? distance = null;
        var compares = false;
        foreach (var action in state.Actions) {
            if (!action.Enabled || action.Finished) continue;
            if (action is SetVelocityByScale { everyFrame: true, gameObject: not null } move &&
                fsm.GetOwnerDefaultTarget(move.gameObject) == fsm.GameObject) running = true;
            if (action is GetXDistance {
                everyFrame: true, gameObject: not null,
                storeResult: { UseVariable: true, Name.Length: > 0 } result
            } look &&
                fsm.GetOwnerDefaultTarget(look.gameObject) == fsm.GameObject && look.target?.Value == target) {
                distance = result.Name;
            }
            if (action is FloatCompare { everyFrame: true } test && test.lessThan?.Name == stop.Name &&
                distance != null && test.float1?.Name == distance) compares = true;
        }
        if (!running || !compares) return null;
        var stops = false;
        var animated = false;
        foreach (var action in windUp.Actions) {
            if (!action.Enabled) continue;
            if (action is SetVelocity2d { everyFrame: false, gameObject: not null, x: { UseVariable: false, Value: 0f } } set &&
                fsm.GetOwnerDefaultTarget(set.gameObject) == fsm.GameObject) stops = true;
            if (ClipDoneEvent(action)?.Name == done.EventName) animated = true;
        }
        return stops && animated ? stop : null;
    }

    private static int StepNumber(CoopSaveUpdate step) => step.FlagValues.Count == 1 ? step.FlagValues[0] : -1;

    /// <summary>
    /// Ends what a timer waits for at once, as though its time ran out, so that it finishes as the game has it as its
    /// state next goes on. Whether the action is a timer.
    /// </summary>
    private static bool EndWait(FsmStateAction action) {
        switch (action) {
            case Wait wait:
                wait.timer = wait.time.Value;
                wait.startTime = FsmTime.RealtimeSinceStartup - wait.time.Value;
                return true;
            case WaitRandom wait:
                wait.timer = wait.time;
                wait.startTime = FsmTime.RealtimeSinceStartup - wait.time;
                return true;
            case RandomWait wait:
                wait.timer = wait.time;
                wait.startTime = FsmTime.RealtimeSinceStartup - wait.time;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// A timed wait may be shortened once the creature has settled.
    /// </summary>
    private static bool StandsStill(Fsm fsm) {
        var creature = OwnCreatures.Owning(fsm.GameObject) ?? fsm.GameObject;
        return !creature.TryGetComponent<Rigidbody2D>(out var body) || body.linearVelocity.sqrMagnitude <= 0.01f;
    }
}
