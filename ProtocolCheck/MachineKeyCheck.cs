extern alias production;

using HutongGames.PlayMaker;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Util;
using SSMP.Game.Client.Save;
using UnityEngine;

namespace ProtocolCheck {
    internal static class MachineKeyCheck {
        public static void Run() {
            var sender = new GameObject();
            var first = sender.AddMachine("Control");
            sender.AddMachine("Other");
            var second = sender.AddMachine("Control");
            var third = sender.AddMachine("Control");
            var receiver = new GameObject();
            var disabled = receiver.AddMachine("Control");
            receiver.AddMachine("Other");
            var active = receiver.AddMachine("Control");
            disabled.isActiveAndEnabled = false;

            Require(MachineKeys.Of(first) == "Control" && MachineKeys.Of(second.Fsm) == "Control#2" &&
                    MachineKeys.Of(third) == "Control#3", "The ordinal must count only siblings of the same name.");
            var packet = new Packet();
            new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.OwnCreature, FsmName = MachineKeys.Of(second), StateName = "Idle"
            }.WriteData(packet);
            var step = new CoopSaveUpdate();
            step.ReadData(new Packet(packet.ToArray()));
            Require(MachineKeys.FindOn(receiver, step.FsmName) == active,
                "A replay must reach the second component even when the first is disabled.");
            Require(MachineKeys.Find(receiver, "Control") == disabled && MachineKeys.FindOn(receiver, "Control") == null,
                "Looking for a disabled component must never select an enabled sibling.");
            Require(MachineKeys.FindOn(receiver, "Control#3") == null &&
                    MachineKeys.Find(receiver, "Unknown") == null, "Missing components must be ignored.");
            var eventsPacket = new Packet();
            new CoopHitUpdate {
                Kind = CoopHitKind.ObjectEvents, Responder = MachineKeys.Of(second)
            }.WriteData(eventsPacket);
            var events = new CoopHitUpdate();
            events.ReadData(new Packet(eventsPacket.ToArray()));
            Require(MachineKeys.FindOn(receiver, events.Responder) == active,
                "A hit responder must address the same component as a creature step.");
            disabled.isActiveAndEnabled = true;
            Require(MachineKeys.Of(active) == "Control#2", "Activation must not renumber siblings.");

            var literal = sender.AddMachine("Control#2");
            var padded = sender.AddMachine("Control#02");
            var names = sender.Machines.Select(MachineKeys.Of).ToList();
            Require(names.Distinct().Count() == names.Count &&
                    sender.Machines.All(machine => MachineKeys.Find(sender, MachineKeys.Of(machine)) == machine) &&
                    MachineKeys.Of(literal) == "Control#2" && MachineKeys.Of(padded) == "Control#02",
                "Literal names and generated ordinals must all round-trip on the same object.");
            var nested = new Fsm { FsmComponent = second, Name = "Nested" };
            Require(MachineKeys.Of(nested) == "Nested", "A RunFSM child keeps its own name.");
            Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-4",
                "A peer using name-only keys must be isolated at the version handshake.");

            Console.WriteLine("FSM keys passed: packet replay, disabled and missing siblings, literal names and handshake.");
        }

        private static void Require(bool condition, string message) {
            if (!condition) {
                throw new InvalidOperationException(message);
            }
        }
    }
}

namespace UnityEngine {
    internal sealed partial class GameObject {
        internal List<PlayMakerFSM> Machines { get; } = [];

        internal PlayMakerFSM AddMachine(string name) {
            var machine = new PlayMakerFSM(this, name);
            Machines.Add(machine);
            return machine;
        }

        public void GetComponents(List<PlayMakerFSM> results) {
            results.Clear();
            results.AddRange(Machines);
        }
    }
}

internal sealed record FsmTemplate(Fsm fsm);

internal sealed class PlayMakerFSM {
    internal static PlayMakerFSM? FindFsmOnGameObject(GameObject actor, string name) =>
        actor.Machines.Find(machine => machine.FsmName == name);
    internal string ActiveStateName => Fsm.ActiveStateName;
    private readonly GameObject _owner;

    internal PlayMakerFSM(GameObject owner, string name) {
        _owner = owner;
        Fsm = new Fsm { Name = name, FsmComponent = this, GameObject = owner };
    }

    public GameObject gameObject => _owner;
    public bool enabled => isActiveAndEnabled;
    public Fsm Fsm { get; set; }
    public FsmTemplate? FsmTemplate { get; set; }
    public FsmState[] FsmStates => Fsm.States;
    public string FsmName => Fsm.Name;
    public bool isActiveAndEnabled { get; set; } = true;
    public void GetComponents(List<PlayMakerFSM> results) => _owner.GetComponents(results);
}
