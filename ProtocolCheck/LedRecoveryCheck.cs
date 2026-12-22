using System.Reflection;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using UnityEngine;

namespace ProtocolCheck {
    internal static class LedRecoveryCheck {
        internal static void Run() {
            var role = OwnCreatures.SceneRole;
            var data = Fsm.EventData;
            try {
                foreach (var promoted in new[] { false, true }) {
                    foreach (var empty in new[] { false, true }) CheckMissedEvent(promoted, empty);
                }
            } finally {
                OwnCreatures.SceneRole = role;
                Fsm.EventData = data;
            }
        }

        private static void CheckMissedEvent(bool promoted, bool empty) {
            var save = new CoopSave(1);
            save.Connect(new CoopSave(2));
            save.Role(!promoted);
            var actor = new GameObject { TestName = "Handmaiden" };
            var control = Make(actor, "Control", "Spin 0", "SUCK TICK", "Spin 1");
            var suck = Make(actor, "Silk Suck", "Tick", "FINISHED", "Range In");
            save.BeginLook(control);
            save.BeginLook(suck);
            if (empty) save.HoldEvent(suck, suck, 1);
            else save.HoldEvent(control, suck, 0);
            save.HoldEvent(suck, suck, 0);
            save.LostLeader();
            if (promoted) {
                save.TickLed();
                Expect(suck.Events.Count == 0 && control.Events.Count == 0, "Observers must wait for authority.");
                save.Role(true);
                save.OnBecomeSceneHost();
            }
            save.TickLed();
            save.TickLed();
            var expected = empty ? "NO SILK" : "FINISHED";
            Expect(suck.Events.SequenceEqual([expected]) && (empty ? control.Events.Count == 0 :
                    control.Events.SequenceEqual(["SUCK TICK"])),
                $"Lost leader: host={!promoted}, empty={empty}, control={control.ActiveStateName}, suck={suck.ActiveStateName}.");
        }

        private static Fsm Make(GameObject actor, string machine, string state, string eventName, string destination) {
            var fsm = actor.AddMachine(machine).Fsm;
            var next = new FsmState(destination);
            var cancel = new FsmState("No Silk");
            fsm.ActiveState = new FsmState(state, new GetPlayerDataInt()) {
                Fsm = fsm,
                Transitions = [
                    new FsmTransition(destination, eventName) { ToFsmState = next },
                    new FsmTransition(cancel.Name, "NO SILK") { ToFsmState = cancel }
                ]
            };
            fsm.States = [fsm.ActiveState, next, cancel];
            fsm.Reenter = _ => throw new InvalidOperationException("Recovery must not restart a silk drain.");
            return fsm;
        }

        private static void Expect(bool ok, string message) {
            if (!ok) throw new InvalidOperationException(message);
        }
    }
}

namespace HutongGames.PlayMaker {
    internal sealed class FsmEventData {
        internal Fsm? SentByFsm { get; init; }
    }

    internal sealed class FsmEventTarget {
        internal static readonly FsmEventTarget TargetSelf = new();
    }

    internal sealed partial class Fsm {
        private FsmState? switchToState;
        internal static FsmEventData EventData = new();
        internal readonly List<string> Events = [];
        internal FsmState? Pending {
            get => switchToState;
            set {
                switchToState = value;
                IsSwitchingState = value != null;
            }
        }
        internal void DoAsItRuns(System.Action run) => run();
        internal void Event(FsmEventTarget target, FsmEvent way) {
            if (target != FsmEventTarget.TargetSelf) throw new InvalidOperationException("A held event was broadcast.");
            Events.Add(way.Name);
            ActiveState = ActiveState!.Transitions.Single(t => t.EventName == way.Name).ToFsmState;
        }
    }
}

namespace SSMP.Game.Client.Entity {
    internal static partial class OwnCreatures {
        internal static bool PlaysSceneHostsStep(HutongGames.PlayMaker.Fsm fsm) => false;
    }
}

namespace SSMP.Game.Client.Save {
    using Fsm = HutongGames.PlayMaker.Fsm;

    internal partial class CoopSave {
        private static readonly FieldInfo? MachineSwitchToStateField = typeof(Fsm).GetField("switchToState",
            BindingFlags.Instance | BindingFlags.NonPublic);
        private Func<bool?>? IsSceneHost => OwnCreatures.SceneRole;
        private static HashSet<FsmState>? ExtractStates(Fsm fsm) => null;
        private static string? ExtractEndOf(HashSet<FsmState> states) => null;

        internal void Role(bool? host, bool connected = true) {
            OwnCreatures.SceneRole = () => host;
            _netClient.IsConnected = connected;
        }
        internal void BeginLook(Fsm fsm) => PlaySilk(fsm, fsm.ActiveState!, new() {
            PlayerId = 3, TargetId = 1, Part = 2, StateName = fsm.ActiveStateName, Sequence = 17
        });
        internal void HoldEvent(Fsm fsm, Fsm sender, int index) {
            var way = fsm.ActiveState!.Transitions[index];
            fsm.LastTransition = way;
            fsm.Pending = way.ToFsmState;
            Fsm.EventData = new FsmEventData { SentByFsm = sender };
            if (!HoldsInLedMove(fsm, way.ToFsmState!)) throw new InvalidOperationException("Expected a held switch.");
            fsm.Pending = null;
        }
        internal void LostLeader() => ForgetLedMovesOf(2);
        internal void TickLed() => UpdateLedMoves();
    }
}
