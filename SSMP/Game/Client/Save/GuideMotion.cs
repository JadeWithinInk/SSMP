using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using FlipGuide = HutongGames.PlayMaker.Actions.RandomlyFlipScale;

namespace SSMP.Game.Client.Save;

internal static class GuideMotion {
    internal static FsmStateAction[]? Find(FsmState[] states, HashSet<string> watching) {
        List<FsmStateAction>? transforms = null;
        var hasGuideMove = false;
        foreach (var state in states) {
            if (state?.Actions == null) {
                return null;
            }

            foreach (var action in state.Actions) {
                if (action is SetPosition2D or TranslateRandom or ClampPosition or FlipGuide) {
                    (transforms ??= []).Add(action);
                    hasGuideMove |= action is not SetPosition2D;
                } else if (action == null || action is not GetFsmBool && !watching.Contains(action.GetType().Name)) {
                    return null;
                }
            }
        }

        return hasGuideMove ? transforms?.ToArray() : null;
    }

    // A guide found by Init may be missing or rebound when the next step arrives.
    internal static bool OnlyExternal(HutongGames.PlayMaker.Fsm fsm, FsmStateAction[] actions, GameObject? root) {
        var owner = fsm.GameObject;
        if (owner == null || actions.Length == 0) {
            return false;
        }

        foreach (var action in actions) {
            var target = action switch {
                SetPosition2D set => set.GameObject,
                TranslateRandom translate => translate.gameObject,
                ClampPosition clamp => clamp.gameObject,
                FlipGuide flip => flip.gameObject,
                _ => null
            };
            var thing = target == null ? null : fsm.GetOwnerDefaultTarget(target);
            if (thing == null || thing == owner || thing == root) {
                return false;
            }
        }

        return true;
    }
}
