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

    private static void TraceWindUpStep(CoopSaveUpdate step, string phase) {
        if (step.PartCount != 0 || !IsAttackWindUp(step.StateName)) {
            return;
        }

        var motion = "";
        if (Logging.CombatSurvey.Enabled && step.Values.Count >= 7) {
            motion = $" hostX={step.Values[0]:F3} hostY={step.Values[1]:F3} hostVx={step.Values[5]:F3}";
            if (phase == "received" && OwnCreatures.Find(step.Scene, step.ObjectPath) is { } creature &&
                creature.TryGetComponent<Rigidbody2D>(out var body)) {
                motion += $" localX={body.position.x:F3} localY={body.position.y:F3} localVx={body.linearVelocity.x:F3}";
            }
        }
        Logger.Info(
            $"[CombatFlow] windup-sync {phase} scene='{step.Scene}' object='{step.ObjectPath}' " +
            $"fsm='{step.FsmName}' from='{step.PartnerKey}' into='{step.StateName}' step={StepNumber(step)}{motion}"
        );
    }

    private static void TraceRunStop(Fsm fsm, CoopSaveUpdate step, float x, float vx) {
        if (!Logging.CombatSurvey.Enabled) return;
        Logger.Info(
            $"[CombatFlow] run-stop scene='{step.Scene}' object='{step.ObjectPath}' fsm='{step.FsmName}' " +
            $"into='{step.StateName}' active='{fsm.ActiveStateName}' step={StepNumber(step)} " +
            $"hostX={step.Values[0]:F3} localX={x:F3} localVx={vx:F3} queued={Time.unscaledTime - step.CameAt:F3}"
        );
    }

    private bool ReachesQueuedStep(Fsm fsm, CoopSaveUpdate step) =>
        ReachesByItself(fsm, step.StateName) || FinishingWindUp(fsm, step);

    private bool FinishingWindUp(Fsm fsm, CoopSaveUpdate step) {
        if (step.PartCount != 0 || fsm.ActiveState is not { } state || step.PartnerKey != state.Name ||
            !IsAttackWindUp(state.Name) || _heldOwnSteps.ContainsKey(fsm) || _ledMoves.ContainsKey(fsm) ||
            _ownWays.Contains(fsm) || PlaysOwnMove(fsm) ||
            (_stepsAfterMove.TryGetValue(fsm, out var after) && after.Exists(entry => entry.Step.PartCount != 0)) ||
            WindUpProgress(state, step.StateName) is not { } progress) {
            return false;
        }

        // The queued step can predate this local wind-up. Give its native exit time to fire, bounded if it stalls.
        return CreatureMotion.WaitForWindUp(step, progress.Played, progress.Length, Time.time);
    }
}
