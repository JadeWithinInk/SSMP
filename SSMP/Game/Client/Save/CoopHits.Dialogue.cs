using System.Reflection;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopHits {
    private static readonly FieldInfo? TinkFsmField = typeof(TinkEffect).GetField("fsm", InstanceFlags);

    internal static bool BlocksDialogueTink(GameObject target, PlayMakerFSM told) {
        var npc = target.GetComponentInParent<PlayMakerNPC>();
        if (npc == null || !CoopSave.IsDialogueFsm(npc, told)) {
            return false;
        }

        if (CoopSave.IsTalking(npc)) {
            return true;
        }

        var found = false;
        foreach (var detector in npc.GetComponentsInChildren<TinkEffect>(true)) {
            if (detector == null || TinkFsmField?.GetValue(detector) as PlayMakerFSM != told) {
                continue;
            }

            if (detector.isActiveAndEnabled) {
                return false;
            }

            found = true;
        }

        return found;
    }
}
