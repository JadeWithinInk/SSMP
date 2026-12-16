using System.Reflection;
using SSMP.Game.Client.Save;
using UnityEngine;

namespace ProtocolCheck {
    internal static class DialogueTinkCheck {
        public static void Run() {
            var owner = new GameObject();
            var dialogue = owner.AddMachine("Dialogue");
            var other = owner.AddMachine("Dialogue");
            var detector = new TinkEffect(dialogue);
            var npc = new PlayMakerNPC(dialogue) { Detectors = [new TinkEffect(other), detector] };

            void Check(PlayMakerFSM target, bool blocked, string stage) {
                if (CoopHits.BlocksDialogueTink(owner, target) != blocked) {
                    throw new InvalidOperationException($"Unexpected remote tink decision during {stage}.");
                }
            }

            Check(dialogue, false, "ordinary mechanism");
            owner.Npc = npc;
            Check(dialogue, false, "idle");
            detector.isActiveAndEnabled = false;
            Check(dialogue, true, "intro before the first line");
            detector.isActiveAndEnabled = true;
            npc.isWaitingToBegin = true;
            Check(dialogue, true, "walk to NPC");
            npc.isWaitingToBegin = false;
            npc.IsRunningDialogue = true;
            Check(dialogue, true, "last line");
            Check(other, false, "unrelated machine on the same NPC");
            npc.CustomEventTarget = other;
            Check(other, true, "custom dialogue");
            npc.CustomEventTarget = null;
            npc.secondaryFsms = [other];
            Check(other, true, "secondary dialogue");
            npc.IsRunningDialogue = false;
            Check(dialogue, false, "control returned");
            detector.isActiveAndEnabled = false;
            npc.Detectors = [detector, new TinkEffect(dialogue)];
            Check(dialogue, false, "one active matching detector");
            npc.Detectors = [];
            Check(dialogue, false, "no known detector");

            Console.WriteLine("Dialogue tink passed: intro, walk, last line, control return and independent machines.");
        }
    }
}

namespace UnityEngine {
    internal sealed partial class GameObject {
        internal PlayMakerNPC? Npc;
        public T? GetComponentInParent<T>() where T : class => Npc as T;
    }
}

namespace SSMP.Game.Client.Save {
    internal partial class CoopHits {
        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    }
}

internal class NPCControlBase {
    public bool isWaitingToBegin;
}

internal sealed class PlayMakerNPC(PlayMakerFSM dialogue) : NPCControlBase {
    public readonly PlayMakerFSM dialogueFsm = dialogue;
    public PlayMakerFSM[] secondaryFsms = [];
    public PlayMakerFSM? CustomEventTarget;
    public bool IsRunningDialogue;
    public TinkEffect[] Detectors = [];
    public T[] GetComponentsInChildren<T>(bool includeInactive) =>
        Detectors.Where(d => includeInactive || d.isActiveAndEnabled).OfType<T>().ToArray();
}

internal sealed class TinkEffect(PlayMakerFSM target) {
    public readonly PlayMakerFSM fsm = target;
    public bool isActiveAndEnabled = true;
}

internal static class InteractManager {
    public static NPCControlBase? BlockingInteractable => null;
}
