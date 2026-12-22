using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;

namespace SSMP.Game.Client.Entity;

using Fsm = HutongGames.PlayMaker.Fsm;

internal readonly record struct TimeLimit(float Seconds) {
    internal const string Prefix = "\0SSMP:remaining:";
    private static readonly ConditionalWeakTable<Fsm, HashSet<string>> Limits = new();

    internal static TimeLimit Capture(float deadline, float now) => new(System.Math.Max(0f, deadline - now));

    internal float At(float now) => Seconds > 0f ? now + Seconds : 0f;

    private static string? VariableOf(FsmStateAction action) {
        var type = action.GetType();
        var field = type.FullName switch {
            "TimeLimitSet" => "storeValue",
            "TimeLimitSetV2" or "TimeLimitSetRandom" => "StoreValue",
            "TimeLimitCheck" => "storedValue",
            "TimeLimitCheckV2" => "StoredValue",
            _ => null
        };
        var stored = field == null ? null : type.GetField(field)?.GetValue(action);
        return stored is FsmFloat { UseVariable: true, Name.Length: > 0 } variable ? variable.Name : null;
    }

    internal static IDisposable? BeforeEntry(FsmState state, ISet<string>? restored) {
        if (restored is not { Count: > 0 } ||
            state is not { IsInitialized: true, ActionsLoaded: true, IsSequence: false }) return null;

        List<FsmStateAction>? skip = null;
        var actions = state.Actions;
        foreach (var name in restored) {
            var setLater = false;
            for (var i = actions.Length - 1; i >= 0; i--) {
                var action = actions[i];
                if (action is not { Enabled: true } || VariableOf(action) != name) continue;
                var type = action.GetType();
                if (type.FullName is not ("TimeLimitSet" or "TimeLimitSetRandom") &&
                    type.GetField("EveryFrame")?.GetValue(action) is not false) continue;

                if (type.FullName is "TimeLimitCheck" or "TimeLimitCheckV2") {
                    if (!setLater) continue;
                } else {
                    setLater = true;
                }
                (skip ??= []).Add(action);
            }
        }

        if (skip == null) return null;
        foreach (var action in skip) action.Enabled = false;
        return new Skipped(skip);
    }

    private sealed class Skipped(List<FsmStateAction> actions) : IDisposable {
        public void Dispose() {
            foreach (var action in actions) action.Enabled = true;
        }
    }

    internal static bool UsesClock(Fsm fsm, string name) {
        if (!fsm.Initialized) return false;
        if (Limits.TryGetValue(fsm, out var limits)) return limits.Contains(name);
        if (fsm.States is not { Length: > 0 } states) return false;

        limits = new HashSet<string>(StringComparer.Ordinal);
        var complete = true;
        foreach (var state in states) {
            if (state is not { IsInitialized: true, ActionsLoaded: true }) {
                complete = false;
                continue;
            }

            foreach (var action in state.Actions) {
                if (action == null) {
                    complete = false;
                    continue;
                }
                if (action.Enabled && VariableOf(action) is { } variable) {
                    limits.Add(variable);
                }
            }
        }

        if (complete) Limits.Add(fsm, limits);
        return limits.Contains(name);
    }
}
