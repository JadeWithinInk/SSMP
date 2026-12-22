using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace SSMP.Game.Client.Entity;

internal sealed partial class ToldValues {
    /// <summary>
    /// The fields of each kind of action in which it stores an object that it found, by type (see
    /// <see cref="ObjectsStoredBy"/>).
    /// </summary>
    private static readonly Dictionary<Type, FieldInfo[]> ObjectStoreFields = new();

    /// <summary>
    /// The names of the variables of its FSM in which an action stores an object that it found, like the nearest of a
    /// kind (see CoopSave.OwnCreatures).
    /// </summary>
    public static IEnumerable<string> ObjectsStoredBy(FsmStateAction action) {
        var type = action.GetType();
        if (!ObjectStoreFields.TryGetValue(type, out var fields)) {
            fields = Array.FindAll(
                type.GetFields(BindingFlags.Instance | BindingFlags.Public),
                field => (field.FieldType == typeof(FsmGameObject) || field.FieldType == typeof(FsmVar)) &&
                         field.Name.StartsWith("store", StringComparison.OrdinalIgnoreCase)
            );
            ObjectStoreFields[type] = fields;
        }

        foreach (var field in fields) {
            switch (field.GetValue(action)) {
                case FsmGameObject { UseVariable: true, Name.Length: > 0 } variable:
                    yield return variable.Name;
                    break;
                case FsmVar { Type: VariableType.GameObject, useVariable: true, variableName.Length: > 0 } variable:
                    yield return variable.variableName;
                    break;
            }
        }
    }

    private static readonly Dictionary<Type, FieldInfo[]> ObjectInputFields = new();

    /// <summary>
    /// The variables in which an FSM keeps what it picked by where a player is, found once for each FSM.
    /// </summary>
    private static readonly ConditionalWeakTable<HutongGames.PlayMaker.Fsm, HashSet<string>> PlayerPicks = new();

    /// <summary>
    /// The variables of an object picked by where a player is that a state works with, like the ring that a hook pirate
    /// throws its hook at and hangs from. Each game picks it by its own player, so the creature would swing to another
    /// ring in each game. It goes with the steps out of every state that uses it, as the picking state is left in the
    /// same frame, before the step that the others wait for.
    /// </summary>
    public static HashSet<string> PlayerPicksUsedIn(
        HutongGames.PlayMaker.Fsm fsm, FsmState state, Predicate<FsmStateAction> picksByPlayer
    ) {
        if (!PlayerPicks.TryGetValue(fsm, out var picks)) {
            picks = [];
            foreach (var each in fsm.States) {
                foreach (var action in each.Actions) {
                    if (action.Enabled && picksByPlayer(action)) {
                        picks.UnionWith(ObjectsStoredBy(action));
                    }
                }
            }
            PlayerPicks.Add(fsm, picks);
        }

        var used = new HashSet<string>();
        if (picks.Count == 0) {
            return used;
        }

        foreach (var action in state.Actions) {
            if (!action.Enabled) {
                continue;
            }

            var type = action.GetType();
            if (!ObjectInputFields.TryGetValue(type, out var fields)) {
                fields = Array.FindAll(
                    type.GetFields(BindingFlags.Instance | BindingFlags.Public),
                    field => field.FieldType == typeof(FsmGameObject)
                );
                ObjectInputFields[type] = fields;
            }

            foreach (var field in fields) {
                if (field.GetValue(action) is FsmGameObject { UseVariable: true } held && picks.Contains(held.Name)) {
                    used.Add(held.Name);
                }
            }
        }

        return used;
    }

    public static HashSet<string> PlayerTargetsIn(FsmState state, Predicate<FsmStateAction> looksAtPlayer) {
        var targets = new HashSet<string>();
        foreach (var action in state.Actions) {
            if (!action.Enabled) {
                continue;
            }

            if (action is SetGameObject { variable: { UseVariable: true, Name.Length: > 0 } destination } copy) {
                if (copy.gameObject is { UseVariable: true } source && targets.Contains(source.Name)) {
                    targets.Add(destination.Name);
                } else {
                    targets.Remove(destination.Name);
                }
            } else {
                foreach (var name in ObjectsStoredBy(action)) {
                    if (looksAtPlayer(action)) {
                        targets.Add(name);
                    } else {
                        targets.Remove(name);
                    }
                }
            }
        }

        return targets;
    }

    public static HashSet<string>? InheritedTargetsAt(
        HutongGames.PlayMaker.Fsm fsm, string? leftThere, string stepState, bool latestStep,
        Predicate<FsmStateAction> looksAtPlayer, Predicate<FsmStateAction> picksByPlayer
    ) {
        if (!latestStep || fsm.ActiveState is not { } current || current.Name != stepState ||
            fsm.PreviousActiveState is not { } left || leftThere != null && left.Name != leftThere) {
            return null;
        }

        var targets = PlayerTargetsIn(left, looksAtPlayer);
        targets.UnionWith(PlayerPicksUsedIn(fsm, left, picksByPlayer));
        if (targets.Count > 0) {
            foreach (var action in current.Actions) {
                if (!action.Enabled) {
                    continue;
                }

                targets.ExceptWith(ObjectsStoredBy(action));
                if (action is SetGameObject { variable: { UseVariable: true } destination }) {
                    targets.Remove(destination.Name);
                }
            }
        }

        return targets;
    }
}
