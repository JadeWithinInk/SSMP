using System.Diagnostics;
using SSMP.Game.Client.Entity;
using SSMP.Logging;
using UnityEngine;
using Location = SSMP.Logging.CombatMetrics.Location;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    private CombatSurveyWaits<Fsm>? _surveyWaits;
    private int _surveyHostFrame = -1;
    private long _surveyHostTick;

    private static Location SurveyLocation(Fsm fsm, string state) =>
        new(fsm.GameObject.scene.name, CombatSurvey.InstanceOf(fsm.FsmComponent), fsm.Name, state);

    private static void TracePatrol(Fsm fsm, string stage) {
        var obj = fsm.GameObject;
        if (obj == null || PatrolSnapshot.ExtraValues(fsm, obj.scene.name, obj.name) == null) {
            return;
        }

        var destination = fsm.Variables.FindFsmGameObject("Destination")?.Value;
        var returning = fsm.Variables.FindFsmBool("Returning")?.Value;
        Logging.Logger.Info(
            $"[CombatFlow] patrol-{stage} object='{OwnCreatures.PlaceOf(obj)}' state='{fsm.ActiveStateName}' " +
            $"returning={returning} destination='{(destination != null ? destination.name : "")}'"
        );
    }

    private void SurveyWaitDecision(Fsm fsm, bool held) {
        var where = SurveyLocation(fsm, fsm.ActiveStateName);
        (_surveyWaits ??= new(CombatMetrics.Sample)).Candidate(fsm, where, held, Stopwatch.GetTimestamp());
    }

    private void FinishSurveyWait(Fsm fsm, string reason) =>
        _surveyWaits?.Finish(fsm, reason, Stopwatch.GetTimestamp());

    internal void ResetSurveyWaits(string reason) {
        _surveyHostFrame = -1;
        _surveyWaits?.Reset(reason, Stopwatch.GetTimestamp());
    }

    private void SurveyCombatFrame() {
        if (_surveyWaits?.Pending is { Count: > 0 } waits) {
            using var snapshot = CreatureReplaySnapshot.Copy(waits);
            foreach (var (fsm, wait) in snapshot.Items) {
                if (fsm.FsmComponent == null || !fsm.FsmComponent.isActiveAndEnabled) {
                    FinishSurveyWait(fsm, "inactive");
                } else if (!_heldOwnSteps.TryGetValue(fsm, out var state) || state != wait.Where.State) {
                    FinishSurveyWait(fsm, "local_transition");
                }
            }
        }

        if (!_netClient.IsConnected || IsSceneHost?.Invoke() != true) {
            _surveyHostFrame = -1;
            return;
        }

        var frame = Time.frameCount;
        if (_surveyHostFrame == frame) return;
        var tick = Stopwatch.GetTimestamp();
        if (_surveyHostFrame >= 0 && _surveyHostFrame == frame - 1) {
            CombatMetrics.Sample("host_frame_interval_ms", new Location(_activeSceneName ?? "", "", "", ""), "",
                (tick - _surveyHostTick) * 1000.0 / Stopwatch.Frequency);
        }
        _surveyHostFrame = frame;
        _surveyHostTick = tick;
    }
}
