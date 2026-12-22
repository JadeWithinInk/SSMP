using System;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    internal static (float Played, float Length)? WindUpProgress(FsmState state, string toState) {
        if (OwnWayOut(state, toState, allowFrameEvents: true) is { } way && Progress(way) is { } progress) {
            return progress;
        }

        foreach (var action in state.Actions) {
            if (!action.Enabled || action.Finished || ClipFrameEvent(action) is not { } trigger ||
                !LeadsTo(state, trigger, toState)) continue;
            var animator = AnimatorOf(action);
            if (animator == null || animator.ClipFps <= 0f || !float.IsFinite(animator.ClipFps) ||
                animator.CurrentClip is not { frames.Length: > 0 } clip ||
                clip.wrapMode is not (tk2dSpriteAnimationClip.WrapMode.Once or tk2dSpriteAnimationClip.WrapMode.Loop
                    or tk2dSpriteAnimationClip.WrapMode.LoopSection)) continue;
            if (action is Tk2dPlayAnimationWithEvents play && play.expectedClip != clip ||
                action is Tk2dPlayAnimationWithEventsV2 playV2 && playV2.expectedClip != clip) continue;

            var match = (action as Tk2dWatchAnimationEventsV2)?.eventInfo?.Value;
            for (var i = 0; i < clip.frames.Length; i++) {
                if (clip.frames[i] is { triggerEvent: true } frame &&
                    (string.IsNullOrEmpty(match) || frame.eventInfo == match)) {
                    return (animator.ClipTimeSeconds, i / animator.ClipFps);
                }
            }
        }
        return null;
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
            _ => ClipProgress(AnimatorOf(way))
        };
    }

    private static tk2dSpriteAnimator? AnimatorOf(FsmStateAction action) => action switch {
        Tk2dPlayAnimationWithEvents play => play._sprite,
        Tk2dPlayAnimationWithEventsV2 play => play._sprite,
        Tk2dWatchAnimationEvents watch => watch._sprite,
        Tk2dWatchAnimationEventsV2 watch => watch._sprite,
        _ => null
    };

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
}
