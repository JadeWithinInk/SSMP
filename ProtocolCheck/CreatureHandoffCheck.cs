using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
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
                CheckDelayedSilkLook();
                CheckFinished();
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

        private static void CheckDelayedSilkLook() {
            var save = new CoopSave(3);
            var original = ThrownThings.FigureOf;
            var resolved = new List<ushort>();
            ThrownThings.FigureOf = (_, sender) => {
                resolved.Add(sender);
                return null;
            };
            try {
                var first = Machine("Handmaiden");
                var second = Machine("Handmaiden 2");
                var delayed = new CoopSaveUpdate { PlayerId = 2, Part = ThrownThings.ThrowersPlayer, StateName = "Spin End" };
                var other = new CoopSaveUpdate { PlayerId = 1, Part = 4, StateName = "Spin Antic", Sequence = 12 };
                save.Connect(new CoopSave(1));
                save.Connect(new CoopSave(2));
                save.Connect(new CoopSave(4));
                Expect(save.FollowSilkStep(second, other) == (4, 12UL), "A numbered look must follow the named leader.");
                var leader = save.FollowSilkStep(first, delayed);
                Expect(leader == (2, 0UL) && resolved.SequenceEqual([(ushort) 1, (ushort) 2]),
                    $"Delayed Spin End followed player {leader.Leader}, resolved by {string.Join(",", resolved)}.");
                var snapshot = new CoopSaveUpdate {
                    PlayerId = 1, Part = 4, PartCount = 9, StateName = "Spin Antic", Sequence = 6
                };
                Expect(save.FollowSilkStep(Machine("entry"), snapshot) == (1, 0UL),
                    "An entry snapshot's death count cannot be a move number.");
                save.SetLeft(2, true);
                Expect(!save.WouldFollow(Machine("left"), delayed),
                    "A deferred move waited again for a player who had left.");
                save.SetLeft(2, false);
                Expect(save.WouldFollow(Machine("returned"), delayed), "A current member could no longer lead a move.");
                save.LosePeer(new CoopSave(2));
                Expect(!save.WouldFollow(Machine("disconnected"), delayed),
                    "A move waited for a disconnected sender.");
            } finally {
                ThrownThings.FigureOf = original;
            }
        }

        private static void CheckFinished() {
            var save = new CoopSave(3);
            var fsm = Machine("stopped").Fsm;
            var calls = 0;
            fsm.Reenter = _ => calls++;
            save.HoldForHost(fsm);
            fsm.Finished = true;
            save.ResumeHolds(true);
            Expect(calls == 0 && save.HeldCount == 1, "An enabled component restarted its stopped FSM.");
            fsm.Finished = false;
            save.ResumeHolds(true);
            save.ResumeHolds(true);
            Expect(calls == 1 && save.HeldCount == 0, "A resumed FSM must re-evaluate its original wait once.");
        }

        private static void Expect(bool condition, string failure) {
            if (!condition) throw new InvalidOperationException(failure);
        }
    }
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed class GetPlayerDataInt : FsmStateAction {
        public Text intName = new("silk");
    }
    internal sealed class PlayerdataIntCompare : FsmStateAction {
        public Text playerdataInt = new("silk");
    }
}

namespace SSMP.Game.Client {
    internal partial class GamePatcher {
        internal static GameObject? TargetOf(GameObject creature) => null;
    }
}

namespace SSMP.Game.Client.Entity {
    internal static partial class OwnCreatures {
        internal static string PlaceOf(GameObject creature) => creature.name;
    }
}

namespace SSMP.Game.Client.Save {
    using Fsm = HutongGames.PlayMaker.Fsm;

    internal partial class CoopSave {
        private const ushort OwnToldPart = 9, OwnStruckPart = 10;
        private readonly Dictionary<Fsm, (ushort Leader, ulong Number)> _ledMoves = [];
        private readonly Dictionary<Fsm, OwnLeap> _ownLeaps = [];
        private readonly Dictionary<Fsm, FsmState> _keptOut = [];
        private readonly HashSet<ushort> _membersWhoLeftRoom = [];
        internal void SetLeft(ushort id, bool left) {
            if (left) _membersWhoLeftRoom.Add(id);
            else _membersWhoLeftRoom.Remove(id);
        }
        private sealed record OwnLeap(string Place, bool Local, string Why) {
            internal HashSet<FsmState> Catch = [];
            internal bool Led;
            internal ulong Move;
        }

        internal (ushort Leader, ulong Number) FollowSilkStep(PlayMakerFSM machine, CoopSaveUpdate step) {
            WouldFollow(machine, step);
            return _ledMoves[machine.Fsm];
        }

        internal bool WouldFollow(PlayMakerFSM machine, CoopSaveUpdate step) {
            var fsm = machine.Fsm;
            fsm.States = [new FsmState("Spin Antic", new GetPlayerDataInt()), new FsmState("Spin Wind Down"),
                new FsmState("Spin End")];
            FollowsSilkLookAsTold(machine, fsm.GetState(step.StateName)!, step);
            return _ledMoves.ContainsKey(fsm);
        }
        private static HashSet<FsmState> MoveOf(Fsm fsm, FsmState first) => [.. fsm.States];
        private void FollowLedMove(Fsm fsm, HashSet<FsmState> states, object? move, ushort leader, ulong number) =>
            _ledMoves[fsm] = (leader, number);
        private static void MeetLedMove(Fsm fsm, ushort leader, ulong number) { }
        private void KeepOut(Fsm fsm, FsmState state) => _keptOut.Add(fsm, state);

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
