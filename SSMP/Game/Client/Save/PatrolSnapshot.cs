using System;
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal static class PatrolSnapshot {
    private const string Fly = "Song Automaton Fly Spike";
    private const string Phase = "Returning";
    private const string Target = "Destination";

    private static bool IsFly(string name) =>
        name == Fly || name.StartsWith(Fly + " (", StringComparison.Ordinal) &&
        name.EndsWith(")", StringComparison.Ordinal) &&
        int.TryParse(name.Substring(Fly.Length + 2, name.Length - Fly.Length - 3), out _);

    private static bool Sets(Fsm fsm, string state, string point) =>
        fsm.GetState(state)?.Actions is { } actions && Array.Exists(actions, action =>
            action is SetGameObject {
                Enabled: true, variable: { UseVariable: true, Name: Target }, gameObject.UseVariable: true
            } set && set.gameObject.Name == point);

    private static FsmBool? Direction(Fsm fsm, string scene, string name) {
        if (scene != "Cog_05" || fsm.Name != "Control" || !IsFly(name) ||
            fsm.GetState("Shift")?.Actions is not { } shift ||
            fsm.GetState("Pick Destination")?.Actions is not { } pick ||
            !Array.Exists(pick, action => action is BoolTest {
                Enabled: true, boolVariable.Name: Phase, isTrue.Name: "START", isFalse.Name: "PATROL"
            }) || !Sets(fsm, "Start", "Start Point") || !Sets(fsm, "Patrol", "Patrol Point")) {
            return null;
        }

        return (Array.Find(shift, action => action is BoolFlip { Enabled: true, boolVariable.Name: Phase })
            as BoolFlip)?.boolVariable;
    }

    internal static string[]? ExtraValues(Fsm fsm, string scene, string name) =>
        Direction(fsm, scene, name) == null ? null : [Phase, Target];

    internal static void BeforeEntry(Fsm fsm, string scene, string name, string state, IEnumerable<string> restored) {
        // The snapshot already contains the result of the host's Shift. Only a fresh entry runs BoolFlip again.
        if (state == "Shift" && Direction(fsm, scene, name) is { } phase && restored.Contains(Phase)) {
            phase.Value = !phase.Value;
        }
    }
}
