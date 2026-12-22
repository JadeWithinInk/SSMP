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
                if (!action.Enabled) continue;
                var type = action.GetType();
                var field = type.FullName switch {
                    "TimeLimitSet" => "storeValue",
                    "TimeLimitSetV2" or "TimeLimitSetRandom" => "StoreValue",
                    "TimeLimitCheck" => "storedValue",
                    "TimeLimitCheckV2" => "StoredValue",
                    _ => null
                };
                var stored = field == null ? null : type.GetField(field)?.GetValue(action);
                if (stored is FsmFloat { UseVariable: true, Name.Length: > 0 } variable) {
                    limits.Add(variable.Name);
                }
            }
        }

        if (complete) Limits.Add(fsm, limits);
        return limits.Contains(name);
    }
}
