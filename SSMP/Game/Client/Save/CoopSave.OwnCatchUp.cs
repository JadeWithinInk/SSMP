using System;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

// SSMP.Fsm hides the Fsm type of PlayMaker in this namespace
using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    internal static bool IsAttackWindUp(string stateName) => CreatureMotion.IsAttackWindUp(stateName);

    private static bool ActivatesHit(Fsm fsm, string name) {
        if (fsm.GetState(name) is not { IsInitialized: true, ActionsLoaded: true } state) return false;
        foreach (var action in state.Actions) {
            if (action is ActivateGameObject { Enabled: true } set && set.activate?.Value == true &&
                set.gameObject != null && fsm.GetOwnerDefaultTarget(set.gameObject) is { } target && target != null &&
                target != fsm.GameObject && target.transform.IsChildOf(fsm.GameObject.transform) &&
                target.TryGetComponent<DamageHero>(out _)) {
                return true;
            }
        }
        return false;
    }

    private void CatchUpBehind(Fsm fsm, CoopSaveUpdate step) {
        if (step.PartCount != 0 || fsm.ActiveState is not { } state || step.PartnerKey != state.Name ||
            _ownWays.Contains(fsm) || _ledMoves.ContainsKey(fsm) || PlaysOwnMove(fsm) ||
            (!CreatureMotion.IsStand(state.Name) &&
             !(state.Name == "Turn" && IsAttackWindUp(step.StateName))) ||
            !StandsStill(fsm) || OwnWayOut(state, step.StateName) is not { } way ||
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

    private static int StepNumber(CoopSaveUpdate step) => step.FlagValues.Count == 1 ? step.FlagValues[0] : -1;

    private static void TraceWindUpStep(CoopSaveUpdate step, string phase) {
        if (step.PartCount != 0 || !IsAttackWindUp(step.StateName)) {
            return;
        }

        Logger.Info(
            $"[CombatFlow] windup-sync {phase} scene='{step.Scene}' object='{step.ObjectPath}' " +
            $"fsm='{step.FsmName}' from='{step.PartnerKey}' into='{step.StateName}' step={StepNumber(step)}"
        );
    }

    private bool ReachesQueuedStep(Fsm fsm, CoopSaveUpdate step) =>
        ReachesByItself(fsm, step.StateName) || FinishingWindUp(fsm, step);

    private bool FinishingWindUp(Fsm fsm, CoopSaveUpdate step) {
        if (step.PartCount != 0 || fsm.ActiveState is not { } state || step.PartnerKey != state.Name ||
            !IsAttackWindUp(state.Name) || _heldOwnSteps.ContainsKey(fsm) || _ledMoves.ContainsKey(fsm) ||
            _ownWays.Contains(fsm) || PlaysOwnMove(fsm) ||
            (_stepsAfterMove.TryGetValue(fsm, out var after) && after.Exists(entry => entry.Step.PartCount != 0)) ||
            OwnWayOut(state, step.StateName, allowFrameEvents: true) is not { } way ||
            Progress(way) is not { } progress) {
            return false;
        }

        // The queued step can predate this local wind-up. Give its native exit time to fire, bounded if it stalls.
        return CreatureMotion.WaitForWindUp(step, progress.Played, progress.Length, Time.time);
    }

    /// <summary>
    /// Finds a native timer or clip completion whose event leads directly to the confirmed step.
    /// </summary>
    private static FsmStateAction? OwnWayOut(FsmState state, string toState, bool allowFrameEvents = false) {
        FsmStateAction? byTimer = null;
        FsmStateAction? byClip = null;
        foreach (var action in state.Actions) {
            if (!action.Enabled) {
                continue;
            }

            if (!allowFrameEvents && ClipFrameEvent(action) != null) {
                return null;
            }

            if (action.Finished) {
                continue;
            }

            if (TimerEvent(state, action) is { } ends) {
                if (LeadsTo(state, ends, toState)) {
                    byTimer ??= action;
                }
            } else if (ClipDoneEvent(action) is { } done && LeadsTo(state, done, toState)) {
                byClip ??= action;
            }
        }

        return byTimer ?? byClip;
    }

    /// <summary>
    /// The event by which a timer ends its state as it runs out, or null for an action that is no timer, or for one
    /// that would not end it: its own event, or with none the end of its state, which comes only once every other
    /// action of the state is through as well.
    /// </summary>
    private static FsmEvent? TimerEvent(FsmState state, FsmStateAction action) {
        var own = action switch {
            Wait wait => wait.finishEvent,
            WaitRandom wait => wait.finishEvent,
            RandomWait wait => wait.finishEvent,
            _ => null
        };
        if (own is { Name.Length: > 0 }) {
            return own;
        }

        return action is Wait or WaitRandom or RandomWait &&
               Array.TrueForAll(state.Actions, each => each == action || !each.Enabled || each.Finished)
            ? FsmEvent.Finished
            : null;
    }

    /// <summary>
    /// Whether an event takes a state straight into a given state.
    /// </summary>
    private static bool LeadsTo(FsmState state, FsmEvent way, string toState) {
        return Array.Exists(state.Transitions, each => each.EventName == way.Name && each.ToState == toState);
    }

    /// <summary>
    /// The event that an action that plays or watches a clip sends as the clip ends, or null for one that sends none
    /// or another action.
    /// </summary>
    private static FsmEvent? ClipDoneEvent(FsmStateAction action) {
        var done = action switch {
            Tk2dPlayAnimationWithEvents play => play.animationCompleteEvent,
            Tk2dPlayAnimationWithEventsV2 play => play.animationCompleteEvent,
            Tk2dWatchAnimationEvents watch => watch.animationCompleteEvent,
            Tk2dWatchAnimationEventsV2 watch => watch.animationCompleteEvent,
            _ => null
        };
        return done is { Name.Length: > 0 } ? done : null;
    }

    /// <summary>
    /// The event that an action that plays or watches a clip sends at a frame of it, or null for one that sends none or
    /// another action.
    /// </summary>
    private static FsmEvent? ClipFrameEvent(FsmStateAction action) {
        var atFrame = action switch {
            Tk2dPlayAnimationWithEvents play => play.animationTriggerEvent,
            Tk2dPlayAnimationWithEventsV2 play => play.animationTriggerEvent,
            Tk2dWatchAnimationEvents watch => watch.animationTriggerEvent,
            Tk2dWatchAnimationEventsV2 watch => watch.animationTriggerEvent,
            _ => null
        };
        return atFrame is { Name.Length: > 0 } ? atFrame : null;
    }

    /// <summary>
    /// How far an action that ends its state is through what it waits for, and how long that is, in seconds: a timer,
    /// or a clip that plays once; or null for a clip that does not end by itself.
    /// </summary>
    private static (float Played, float Length)? Progress(FsmStateAction way) {
        return way switch {
            Wait wait => (wait.timer, wait.time.Value),
            WaitRandom wait => (wait.timer, wait.time),
            RandomWait wait => (wait.timer, wait.time),
            Tk2dPlayAnimationWithEvents play => ClipProgress(play._sprite),
            Tk2dPlayAnimationWithEventsV2 play => ClipProgress(play._sprite),
            Tk2dWatchAnimationEvents watch => ClipProgress(watch._sprite),
            Tk2dWatchAnimationEventsV2 watch => ClipProgress(watch._sprite),
            _ => null
        };
    }

    /// <summary>
    /// How far a sprite is through the clip that it plays once, and how long that is at its speed, in seconds; or null
    /// for one that plays none, or one that goes round.
    /// </summary>
    private static (float Played, float Length)? ClipProgress(tk2dSpriteAnimator? animator) {
        return animator != null &&
               animator.CurrentClip is { wrapMode: tk2dSpriteAnimationClip.WrapMode.Once, frames.Length: > 0 } clip &&
               animator.ClipFps > 0f
            ? (animator.ClipTimeSeconds, clip.frames.Length / animator.ClipFps)
            : null;
    }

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
