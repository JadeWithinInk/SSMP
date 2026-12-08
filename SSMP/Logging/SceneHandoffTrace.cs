using SSMP.Networking.Packet.Data;

namespace SSMP.Logging;

internal static class SceneHandoffTrace {
    [System.Diagnostics.Conditional("SSMP_TRACE_SCENE_HANDOFF")]
    internal static void Enqueued(CoopSaveUpdate update, ushort[]? roomTargets) {
        if (roomTargets is not { Length: 0 }) Record("client-enqueued", update);
    }

    [System.Diagnostics.Conditional("SSMP_TRACE_SCENE_HANDOFF")]
    internal static void Record(string stage, CoopSaveUpdate update, ushort? sender = null, bool? host = null,
        string? before = null, string? after = null) {
        if (update.Kind == CoopSaveUpdateKind.RescueLost) {
            Logger.Info($"[Scene handoff] {stage} source={sender?.ToString() ?? "local"} scene='{update.Scene}' permanent-death visit={update.Sequence}");
            return;
        }
        if (update.Kind != CoopSaveUpdateKind.OwnCreature || update.PartCount != 0 || update.FlagValues.Count != 1) {
            return;
        }

        Logger.Info($"[Scene handoff] {stage} source={sender?.ToString() ?? "local"} scene='{update.Scene}' step={update.FlagValues[0]} " +
                    $"object='{update.ObjectPath}' fsm='{update.FsmName}' target='{update.StateName}'" +
                    (host.HasValue ? $" serverSceneHost={host}" : "") +
                    (after != null ? $" before='{before}' after='{after}'" : ""));
    }
}
