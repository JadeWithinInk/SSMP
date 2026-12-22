using HutongGames.PlayMaker;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;
using UnityEngine;

namespace ProtocolCheck {
    internal static class CreatureHandoffCheck {
        internal static void Run() {
            var oldRole = OwnCreatures.SceneRole;
            try {
                CheckHolds();
                CheckNestedReset();
                CheckKeptSteps();
            } finally {
                OwnCreatures.SceneRole = oldRole;
            }
        }

        private static PlayMakerFSM Machine(string name) {
            var machine = new GameObject { TestName = name }.AddMachine("Control");
            machine.Fsm.ActiveState = new FsmState("Choose");
            return machine;
        }

        private static void CheckHolds() {
            var save = new CoopSave(1);
            var active = Machine("active");
            var paused = Machine("inactive");
            var switching = Machine("switching");
            var moved = Machine("moved");
            var replaced = Machine("replaced");
            var calls = new List<string>();
            foreach (var machine in new[] { active, paused, switching, moved, replaced }) {
                save.HoldForHost(machine.Fsm);
                machine.Fsm.Reenter = state => calls.Add(machine.gameObject.name + "/" + state);
            }
            paused.isActiveAndEnabled = false;
            switching.Fsm.IsSwitchingState = true;
            moved.Fsm.ActiveState = new FsmState("Leap");
            replaced.Fsm = new Fsm { FsmComponent = replaced, ActiveState = new FsmState("Choose") };
            save.ResumeHolds(null);
            save.ResumeHolds(false);
            Expect(calls.Count == 0, "An undecided player or observer resumed the host's work.");
            save.OnBecomeSceneHost();
            save.ResumeHolds(true);
            Expect(calls.SequenceEqual(["active/Choose"]), "Unexpected handoff entries: " + string.Join(", ", calls));
            Expect(save.HeldCount == 2, "Only temporary inactivity and a pending transition can postpone re-entry.");
            paused.isActiveAndEnabled = true;
            switching.Fsm.IsSwitchingState = false;
            switching.Fsm.ActiveState = new FsmState("Charge");
            save.ResumeHolds(true);
            save.ResumeHolds(true);
            Expect(calls.SequenceEqual(["active/Choose", "inactive/Choose"]) && save.HeldCount == 0,
                "A changed state must win and a resumed state must run once.");
            save.HoldForHost(active.Fsm);
            save.ResumeHolds(false, connected: false);
            Expect(calls.Count == 3 && save.HeldCount == 0, "Disconnect did not release the local FSM.");
        }

        private static void CheckNestedReset() {
            var save = new CoopSave(2);
            var calls = 0;
            foreach (var name in new[] { "first", "second" }) {
                var machine = Machine(name);
                save.HoldForHost(machine.Fsm);
                machine.Fsm.Reenter = _ => {
                    if (++calls == 1) save.OnBecomeSceneHost();
                };
            }
            save.ResumeHolds(true);
            Expect(calls == 1 && save.HeldCount == 1, "Old handoff continued through a nested assignment.");
            save.ResumeHolds(true);
            Expect(calls == 2 && save.HeldCount == 0, "Remaining FSM did not resume in the new assignment.");
        }

        private static void CheckKeptSteps() {
            var save = new CoopSave(3);
            var old = new CoopSave(1);
            var next = new CoopSave(2);
            var fsm = Machine("follower").Fsm;
            var stale = new CoopSaveUpdate { StateName = "Windup", FlagValues = [7] };
            var first = new CoopSaveUpdate { StateName = "Fire", FlagValues = [8] };
            var later = new CoopSaveUpdate { StateName = "Fire", FlagValues = [8] };
            save.KeepForTest(fsm, old, stale);
            save.KeepForTest(fsm, old, first);
            save.KeepForTest(fsm, next, later);
            Expect(save.ReachForTest(fsm, "Missing") == null && save.ReachForTest(fsm, "Fire") == first &&
                save.ReachForTest(fsm, "Fire") == later && save.ReachForTest(fsm, "Fire") == null,
                "A local entry consumed a different queued step.");
        }

        private static void Expect(bool condition, string failure) {
            if (!condition) throw new InvalidOperationException(failure);
        }
    }
}

namespace SSMP.Game.Client.Save {
    using Fsm = HutongGames.PlayMaker.Fsm;

    internal partial class CoopSave {
        internal void HoldForHost(Fsm fsm) => _heldOwnSteps[fsm] = fsm.ActiveStateName;
        internal int HeldCount => _heldOwnSteps.Count;
        internal void ResumeHolds(bool? host, bool connected = true) {
            OwnCreatures.SceneRole = () => host;
            _netClient.IsConnected = connected;
            UpdateOwnCreatureHolds();
        }
        internal void KeepForTest(Fsm fsm, CoopSave sender, CoopSaveUpdate step) {
            if (!_keptOwnSteps.TryGetValue(fsm, out var queue)) _keptOwnSteps[fsm] = queue = new();
            queue.Enqueue((sender.Self, step, true));
        }
        internal CoopSaveUpdate? ReachForTest(Fsm fsm, string state) => ReachKeptStep(fsm, state);
    }
}
