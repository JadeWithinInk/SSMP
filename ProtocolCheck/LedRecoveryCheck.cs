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
                CheckInvalidations();
                CheckOwnership();
                CheckDisabled();
                CheckLateFinished();
                CheckUnrelatedAttempt();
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
            Expect(suck.LastSource == suck && (empty || control.LastSource == suck),
                "The recovered signal no longer came from its original FSM.");
        }

        private static (CoopSave Save, HealthManager Health, Fsm Machine) Setup(bool host = true, bool silk = true) {
            var save = new CoopSave(1);
            save.Connect(new CoopSave(2));
            save.Role(host);
            var health = new HealthManager { hp = 5, hasStarted = true };
            var actor = new GameObject { TestName = "Handmaiden", Health = health };
            var fsm = Make(actor, "Silk Suck", "Tick", "FINISHED", "Range In");
            if (silk) save.BeginLook(fsm);
            else save.BeginGrab(fsm);
            return (save, health, fsm);
        }

        private static void CheckInvalidations() {
            foreach (var reason in new[] { "changed", "authority", "new-leader", "stale", "dead", "replaced",
                         "global", "external", "unknown", "handler", "unloaded", "retargeted", "grab", "restart", "payload" }) {
                var (save, health, fsm) = Setup(silk: reason != "grab");
                var source = fsm.ActiveState!;
                var way = source.Transitions[0];
                if (reason == "global") fsm.GlobalTransitions = [new FsmTransition("Other", way.EventName)];
                if (reason == "handler") source.HandlesOnEvent = true;
                if (reason == "unloaded") way.ToFsmState!.ActionsLoaded = false;
                if (reason == "payload") {
                    source.Transitions[0] = way with { ToFsmState = new FsmState("Range In", new GetEventInfo()) };
                }
                save.HoldEvent(fsm, reason == "unknown" ? null :
                    reason == "external" ? new GameObject().AddMachine("Other").Fsm : fsm, 0,
                    pending: reason != "stale");
                if (reason == "authority") save.AcceptLeader(fsm);
                save.LostLeader();
                switch (reason) {
                    case "changed": fsm.ActiveState = new FsmState("Tick"); break;
                    case "retargeted": source.Transitions[0] = new FsmTransition("Other", way.EventName); break;
                    case "dead": health.hp = 0; break;
                    case "replaced": fsm.FsmComponent!.Fsm = new Fsm(); break;
                    case "new-leader": save.BeginLook(fsm); break;
                    case "restart": save.RestartAt(fsm); break;
                }
                save.TickLed();
                save.TickLed();
                Expect(fsm.Events.Count == 0, $"A stale or unsupported transition ran after {reason}.");
            }
        }

        private static void CheckOwnership() {
            foreach (var disconnect in new[] { false, true }) {
                var (save, _, fsm) = Setup(host: false);
                save.HoldEvent(fsm, fsm, 0);
                save.TickLed();
                Expect(fsm.Events.Count == 0, "Recovery ran before handoff.");
                if (disconnect) {
                    save.Role(null, connected: false);
                    save.LostLeader();
                } else {
                    save.Role(true);
                    save.OnBecomeSceneHost();
                }
                save.TickLed();
                save.TickLed();
                Expect(fsm.Events.SequenceEqual(["FINISHED"]), "The successor or offline player failed to resume.");
            }
        }

        private static void CheckDisabled() {
            var (save, _, fsm) = Setup();
            save.HoldEvent(fsm, fsm, 0);
            save.LostLeader();
            fsm.FsmComponent!.isActiveAndEnabled = false;
            save.TickLed();
            Expect(fsm.Events.Count == 0, "A disabled FSM consumed an event.");
            fsm.FsmComponent.isActiveAndEnabled = true;
            save.TickLed();
            Expect(fsm.Events.SequenceEqual(["FINISHED"]), "Temporary disable discarded a pending exit.");
        }

        private static void CheckLateFinished() {
            foreach (var promoted in new[] { false, true }) {
                var (save, _, fsm) = Setup(host: !promoted);
                save.HoldEvent(fsm, fsm, 1);
                save.LostLeader();
                save.HoldEvent(fsm, fsm, 0);
                if (promoted) {
                    save.Role(true);
                    save.OnBecomeSceneHost();
                }
                save.TickLed();
                Expect(fsm.Events.SequenceEqual(["NO SILK"]), "Late FINISHED replaced the interrupted NO SILK.");
            }
        }

        private static void CheckUnrelatedAttempt() {
            var (save, _, fsm) = Setup();
            save.HoldEvent(fsm, fsm, 1, pending: false);
            save.HoldEvent(fsm, fsm, 0);
            save.LostLeader();
            save.TickLed();
            Expect(fsm.Events.SequenceEqual(["FINISHED"]), "An unrelated SetState hid a later native transition.");
        }

        private sealed class GetEventInfo : FsmStateAction;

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
        internal FsmState? SentByState { get; init; }
        internal FsmStateAction? SentByAction { get; init; }
    }

    internal sealed partial class Fsm {
        private FsmState? switchToState;
        internal static FsmEventData EventData = new();
        internal readonly List<string> Events = [];
        internal Fsm? LastSource;
        internal FsmState? Pending {
            get => switchToState;
            set {
                switchToState = value;
                IsSwitchingState = value != null;
            }
        }
        internal void DoAsItRuns(System.Action run) => run();
        internal void ProcessEvent(FsmEvent way, FsmEventData data) {
            LastSource = data.SentByFsm;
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
        internal void BeginLook(Fsm fsm) {
            if (IsSceneHost?.Invoke() == true) {
                var previous = ThrownThings.CodeOf;
                try {
                    ThrownThings.CodeOf = _ => 2;
                    if (StartsOthersSilkLook(fsm, fsm.ActiveState!, fsm.GameObject) == 0) {
                        throw new InvalidOperationException("The scene host did not start a led silk move.");
                    }
                } finally {
                    ThrownThings.CodeOf = previous;
                }
            } else {
                PlaySilk(fsm, fsm.ActiveState!, new() {
                    PlayerId = 3, TargetId = 1, Part = 2, StateName = fsm.ActiveStateName, Sequence = 17
                });
            }
        }
        internal void BeginGrab(Fsm fsm) => FollowLedMove(fsm, [.. fsm.States], null, 2, 1);
        internal void AcceptLeader(Fsm fsm) {
            _ledStep = (fsm, fsm.ActiveStateName);
            if (HoldsInLedMove(fsm, fsm.ActiveState!)) throw new InvalidOperationException("Leader step was held.");
        }
        internal void RestartAt(Fsm fsm) => ForgetSilkExit(fsm);
        internal void HoldEvent(Fsm fsm, Fsm? sender, int index, bool pending = true) {
            var way = fsm.ActiveState!.Transitions[index];
            fsm.LastTransition = way;
            fsm.Pending = pending ? way.ToFsmState : null;
            Fsm.EventData = new FsmEventData { SentByFsm = sender };
            if (!HoldsInLedMove(fsm, way.ToFsmState!)) throw new InvalidOperationException("Expected a held switch.");
            fsm.Pending = null;
        }
        internal void LostLeader() => ForgetLedMovesOf(2);
        internal void TickLed() => UpdateLedMoves();
    }
}
