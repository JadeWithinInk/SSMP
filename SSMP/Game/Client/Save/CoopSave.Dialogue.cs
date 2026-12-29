using System;
using System.Reflection;
using HutongGames.PlayMaker;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    private static readonly FieldInfo? DialogueFsmField = typeof(PlayMakerNPC).GetField("dialogueFsm", InstanceFlags);
    private static readonly FieldInfo? SecondaryFsmsField = typeof(PlayMakerNPC).GetField("secondaryFsms", InstanceFlags);
    private static readonly FieldInfo? WaitingToBeginField = typeof(NPCControlBase).GetField("isWaitingToBegin", InstanceFlags);

    internal static FsmState JournalDialogueState(Fsm fsm, FsmState next, string scene, string path,
        bool accepted, bool completed) {
        if (accepted || completed || scene != "Halfway_01" || path != "_NPCs/Hunter Fan Control/Nuu" ||
            fsm.Name != "Dialogue" || fsm.ActiveStateName != "Has Journal?" || next.Name != "Convo Choice") {
            return next;
        }

        return fsm.GetState("Journal Repeat") ?? next;
    }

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
