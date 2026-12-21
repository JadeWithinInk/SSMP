using System;
using System.Reflection;

namespace SSMP.Game.Client;

internal static class ArenaGate<T> where T : class {
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FieldInfo? StartState = typeof(T).GetField("startState", Flags);
    private static readonly FieldInfo? Closed = typeof(T).GetField("isClosed", Flags);
    private static readonly FieldInfo? Activated = typeof(T).GetField("activated", Flags);

    private static bool StartsOpen(T gate) => StartState?.GetValue(gate) is Enum state &&
        state.ToString() == "StartOpen";

    internal static void ForceClose(T gate, Action<T> close) {
        var wasOpen = StartsOpen(gate) && Closed?.GetValue(gate) is false &&
            Activated is { IsInitOnly: false } && Activated.GetValue(gate) is true;
        close(gate);
        if (wasOpen && Closed!.GetValue(gate) is true) {
            Activated!.SetValue(gate, false);
        }
    }

    internal static bool NeedsOpen(T gate) =>
        StartsOpen(gate) && Closed?.GetValue(gate) is true && Activated?.GetValue(gate) is false;
}
