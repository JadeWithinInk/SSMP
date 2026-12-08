using System;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using SSMP.Logging;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client;

internal partial class GamePatcher {
    private ILHook? _surveyPositionHook;

    private void ObserveSurveyPositions() {
        var method = typeof(GetPosition).GetMethod("DoGetPosition", InstanceNonPublicFlags);
        if (method == null) {
            Logger.Warn("[Combat survey] GetPosition.DoGetPosition unavailable; native position reads unobserved");
            return;
        }
        try {
            _surveyPositionHook = new ILHook(method, il => {
                var c = new ILCursor(il);
                ILLabel? read = null;
                if (!c.TryGotoNext(MoveType.After,
                        i => i.Operand is MethodReference { Name: "get_cachedTransform" },
                        i => i.MatchCallvirt<Transform>("get_localPosition"),
                        i => i.MatchBr(out read),
                        i => i.MatchLdarg(0),
                        i => i.Operand is MethodReference { Name: "get_cachedTransform" },
                        i => i.MatchCallvirt<Transform>("get_position"),
                        i => i.MatchStloc(out _) && i == read?.Target)) {
                    Logger.Warn("[Combat survey] GetPosition read pattern unavailable; native position reads unobserved");
                    return;
                }
                c.Emit(OpCodes.Ldarg_0);
                c.EmitDelegate<Action<GetPosition>>(SawNativePosition);
            });
        } catch (Exception e) {
            Logger.Warn($"[Combat survey] Could not observe native position reads: {e.Message}");
        }
    }

    private static void SawNativePosition(GetPosition action) {
        if (!CombatSurvey.Enabled || action.cachedTransform == null) return;
        var target = action.cachedTransform.gameObject;
        if (!PlayerTargetRegistry.CanRetargetTo(target)) return;
        var local = HeroController.SilentInstance is { } hero && target == hero.gameObject;
        var world = action.space == Space.World;
        var detail = local
            ? world ? "GetPosition/local_player/world" : "GetPosition/local_player/local"
            : world ? "GetPosition/remote_player/world" : "GetPosition/remote_player/local";
        SurveyAction(action, "player_position_read", detail);
    }

    private static void SurveyAction(FsmStateAction action, string metric, string detail) {
        if (action.Fsm?.FsmComponent is not { } machine || machine == null || action.State == null) return;
        var instance = CombatSurvey.InstanceOf(machine);
        if (instance.Length == 0) return;
        var where = new CombatMetrics.Location(machine.gameObject.scene.name, instance, machine.FsmName, action.State.Name);
        CombatMetrics.Sample(metric, where, detail, 1);
    }
}
