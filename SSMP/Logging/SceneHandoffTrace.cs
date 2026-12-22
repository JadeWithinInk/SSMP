using System.Collections.Generic;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet;
using SSMP.Networking.Packet.Data;

namespace SSMP.Logging;

internal static class SceneHandoffTrace {
    [System.Diagnostics.Conditional("SSMP_TRACE_SCENE_HANDOFF")]
    internal static void NoMembers(UnityEngine.Component component, ushort? part = null,
        int? localLoss = null, bool tagTick = false) {
        if (component is not HealthManager health || health == null ||
            OwnCreatures.PathOf(health.gameObject) is not { } at) return;
        var kind = localLoss.HasValue ? $"localLoss={localLoss} tagTick={tagTick}" :
            part.HasValue ? $"part={part}" : $"attempt strike={CoopHits.LocalStrikeNumber}";
        Logger.Info($"[Scene handoff] health client-no-members source=local selected=[] {kind} " +
                    $"scene='{at.Scene}' object='{at.Path}'");
    }

    [System.Diagnostics.Conditional("SSMP_TRACE_SCENE_HANDOFF")]
    internal static void HitHealth(string stage, CoopHitUpdate hit, HealthManager? health, int? accepted = null) {
        if (!IsHealth(hit)) return;
        var state = health == null ? "removed" :
            $"healthObject='{OwnCreatures.PathOf(health.gameObject)?.Path ?? "?"}' instance={health.GetInstanceID()} " +
            $"hp={health.hp} localSets={OwnLosses.SetsOf(health)} started={health.hasStarted}";
        Health(stage, hit, result: accepted.HasValue ? $"accepted={accepted} {state}" : state);
    }

    internal static bool IsHealth(IPacketData data) => data is CoopHitUpdate { Kind: CoopHitKind.Object, Took: not 0 }
        or CoopSaveUpdate {
            Kind: CoopSaveUpdateKind.OwnCreature,
            PartCount: CoopSave.OwnLossPart or CoopSave.OwnSetPart or CoopSave.OwnHealPart
        }
        or CoopSaveUpdate {
            Kind: CoopSaveUpdateKind.OwnCreature, PartCount: CoopSave.OwnToldPart,
            Values.Count: > CoopSave.OwnHealthValue
        };

    [System.Diagnostics.Conditional("SSMP_TRACE_SCENE_HANDOFF")]
    internal static void Queued(List<IPacketData>? updates) {
        if (updates == null) return;
        foreach (var update in updates) Health("client-enqueued", update, local: true);
    }

    [System.Diagnostics.Conditional("SSMP_TRACE_SCENE_HANDOFF")]
    internal static void Health(string stage, IPacketData data, bool local = false, ushort[]? selected = null,
        List<ushort>? resolved = null, bool? host = null, ushort? recipient = null, string? result = null) {
        if (data is not CoopEvent update || !IsHealth(update)) return;
        string fields;
        switch (update) {
            case CoopHitUpdate hit:
                fields = $"hit scene='{hit.Scene}' object='{hit.Path}' index={hit.Index} sets={hit.Sets} " +
                         $"amount={hit.Took} strike={hit.Strike} extra={hit.ExtraDamage} relay={hit.FromSceneHost}";
                break;
            case CoopSaveUpdate { PartCount: CoopSave.OwnToldPart } state:
                fields = $"part={state.PartCount} scene='{state.Scene}' object='{state.ObjectPath}' " +
                         $"origin=state life={state.Sequence} reportedHp={(int) state.Values[CoopSave.OwnHealthValue]} " +
                         $"fsm='{state.FsmName}' state='{state.StateName}'";
                break;
            case CoopSaveUpdate word:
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
