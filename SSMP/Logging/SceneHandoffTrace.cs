using System.Collections.Generic;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet;
using SSMP.Networking.Packet.Data;

namespace SSMP.Logging;

internal static class SceneHandoffTrace {
    [System.Diagnostics.Conditional("SSMP_TRACE_SCENE_HANDOFF")]
    internal static void Health(string stage, IPacketData data, bool local = false, ushort[]? selected = null,
        List<ushort>? resolved = null, bool? host = null, ushort? recipient = null, string? result = null) {
        if (data is not CoopEvent update) return;
        string fields;
        switch (update) {
            case CoopHitUpdate { Took: not 0 } hit:
                fields = $"hit scene='{hit.Scene}' object='{hit.Path}' sets={hit.Sets} amount={hit.Took} " +
                         $"strike={hit.Strike} extra={hit.ExtraDamage}";
                break;
            case CoopSaveUpdate { Kind: CoopSaveUpdateKind.OwnCreature,
                PartCount: CoopSave.OwnLossPart or CoopSave.OwnSetPart or CoopSave.OwnHealPart } word:
                var amount = word.Amounts is [var value] ? value.ToString() : "invalid";
                fields = $"part={word.PartCount} scene='{word.Scene}' object='{word.ObjectPath}' sets={word.Key} amount={amount}";
                if (word.PartCount == CoopSave.OwnSetPart) {
                    fields += string.IsNullOrEmpty(word.FsmName) && string.IsNullOrEmpty(word.StateName)
                        ? " origin=snapshot"
                        : $" origin=action fsm='{word.FsmName}' state='{word.StateName}'";
                }
                break;
            default:
                return;
        }

        var source = local || selected != null ? "local" : update.PlayerId.ToString();
        var address = selected != null ? $"selected=[{string.Join(",", selected)}]" :
            update.RoomTargets is { } room ? $"order={update.Order} room=[{string.Join(",", room)}]" :
            $"order={update.Order} target={update.TargetId}";
        Logger.Info($"[Scene handoff] health {stage} source={source} {address} {fields}" +
                    (resolved != null ? $" resolved=[{string.Join(",", resolved)}]" : "") +
                    (host.HasValue ? $" serverSceneHost={host}" : "") +
                    (recipient.HasValue ? $" recipient={recipient}" : "") +
                    (result != null ? $" {result}" : ""));
    }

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
