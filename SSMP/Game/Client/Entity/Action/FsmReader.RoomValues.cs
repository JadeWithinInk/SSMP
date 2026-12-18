using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;

namespace SSMP.Game.Client.Entity.Action;

using Fsm = HutongGames.PlayMaker.Fsm;

internal static partial class FsmReader {
    internal static bool ReadyForMovement(Fsm? fsm) {
        if (fsm is not { Initialized: true, States.Length: > 0 }) return false;
        foreach (var state in fsm.States) {
            if (state is not { IsInitialized: true, ActionsLoaded: true }) return false;
            if (Array.Exists(state.Actions, static action => action == null)) return false;
        }

        return true;
    }

    internal static void CollectVariableWrites(
        Dictionary<string, HashSet<string>> writesByFsm, Fsm fsm
    ) {
        foreach (var state in fsm.States ?? []) {
            if (state == null) continue;
            foreach (var action in WriterActions(fsm, state)) {
                if (VariableSetOnAnother(action) is not { } written) {
                    continue;
                }

                if (!writesByFsm.TryGetValue(written.Fsm, out var variables)) {
                    variables = new HashSet<string>(StringComparer.Ordinal);
                    writesByFsm[written.Fsm] = variables;
                }

                variables.Add(written.Variable);
            }
        }
    }

    private static FsmStateAction[] WriterActions(Fsm fsm, FsmState state) {
        if (state.IsInitialized && state.ActionsLoaded) return state.Actions;
        if (state.ActionData?.ActionNames is not { } names || !names.Exists(IsWriter)) return [];

        var copy = new FsmState(fsm);
        copy.CopyActionData(state);
        return copy.Actions;
    }

    private static bool IsWriter(string name) => name is
        "HutongGames.PlayMaker.Actions.SetFsmBool" or "HutongGames.PlayMaker.Actions.SetFsmInt" or
        "HutongGames.PlayMaker.Actions.SetFsmFloat" or "HutongGames.PlayMaker.Actions.FsmIntAdd" or
        "SetFsmBool" or "SetFsmInt" or "SetFsmFloat" or "FsmIntAdd";

    /// <summary>
    /// The state machine and the variable of it that an action sets a switch or a number of, or adds to a number of,
    /// on another state machine than its own, or null for an action that sets none.
    /// </summary>
    private static (string Fsm, string Variable)? VariableSetOnAnother(FsmStateAction action) {
        var (fsmName, variableName) = action switch {
            HutongGames.PlayMaker.Actions.SetFsmBool set => (set.fsmName, set.variableName),
            HutongGames.PlayMaker.Actions.SetFsmInt set => (set.fsmName, set.variableName),
            HutongGames.PlayMaker.Actions.SetFsmFloat set => (set.fsmName, set.variableName),
            HutongGames.PlayMaker.Actions.FsmIntAdd add => (add.fsmName, add.variableName),
            _ => (null, null)
        };
        return fsmName?.Value is { Length: > 0 } fsm && variableName?.Value is { Length: > 0 } variable
            ? (fsm, variable)
            : null;
    }
}
