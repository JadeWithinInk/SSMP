using System;
using System.Reflection;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private static readonly FieldInfo? DialogueFsmField = typeof(PlayMakerNPC).GetField("dialogueFsm", InstanceFlags);
    private static readonly FieldInfo? SecondaryFsmsField = typeof(PlayMakerNPC).GetField("secondaryFsms", InstanceFlags);
    private static readonly FieldInfo? WaitingToBeginField = typeof(NPCControlBase).GetField("isWaitingToBegin", InstanceFlags);

    /// <summary>
    /// Whether a character talks to the local hero or is about to, while the hero walks up to it. A wish board is in use
    /// until it gives the hero control back, after its last reward or donation.
    /// </summary>
    internal static bool IsTalking(NPCControlBase? npc) {
        if (npc == null) {
            return false;
        }

        return WaitingToBeginField?.GetValue(npc) is true ||
               (npc is PlayMakerNPC playMakerNpc
                   ? playMakerNpc.IsRunningDialogue
                   : InteractManager.BlockingInteractable == npc);
    }

    internal static bool IsDialogueFsm(PlayMakerNPC npc, PlayMakerFSM fsm) {
        return npc.CustomEventTarget == fsm || DialogueFsmField?.GetValue(npc) as PlayMakerFSM == fsm ||
               SecondaryFsmsField?.GetValue(npc) is PlayMakerFSM[] secondary && Array.IndexOf(secondary, fsm) >= 0;
    }
}
