using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Save;
using UnityEngine;

namespace ProtocolCheck {
    internal static class PatrolSnapshotCheck {
        internal static void Run() {
            const string scene = "Cog_05", fly = "Song Automaton Fly Spike";
            var phase = new FsmBool("Returning");
            var flip = new BoolFlip { boolVariable = phase };
            var pick = new BoolTest { boolVariable = phase, isTrue = new("START"), isFalse = new("PATROL") };
            var fsm = new GameObject().AddMachine("Control").Fsm;
            fsm.States = [
                new("Shift", new FsmStateAction(), flip),
                new("Pick Destination", pick),
                new("Start", new SetGameObject { variable = new("Destination"), gameObject = new("Start Point") }),
                new("Patrol", new SetGameObject { variable = new("Destination"), gameObject = new("Patrol Point") })
            ];

            var extra = PatrolSnapshot.ExtraValues(fsm, scene, fly);
            if (extra == null || !extra.SequenceEqual(["Returning", "Destination"]) ||
                PatrolSnapshot.ExtraValues(fsm, scene, fly + " (2)") == null ||
                PatrolSnapshot.ExtraValues(fsm, scene, fly + " BG") != null ||
                PatrolSnapshot.ExtraValues(fsm, "Cog_08", fly) != null) {
                throw new InvalidOperationException("Only the shared patrol must restore its target and phase.");
            }

            foreach (var state in new[] { "To Patrol V", "To Patrol H", "To Patrol Antic", "Spikes Out 2", "Shift" }) {
                foreach (var returning in new[] { true, false }) {
                    foreach (var enter in new[] { true, false }) {
                        var expected = returning ? "Start Point" : "Patrol Point";
                        var destination = returning ? "Patrol Point" : "Start Point";
                        phase.Value = !returning;
                        for (var pass = 0; pass < 2; pass++) {
                            if (extra.Contains("Returning")) phase.Value = returning;
                            if (extra.Contains("Destination")) destination = expected;
                            if (enter && pass == 0) {
                                PatrolSnapshot.BeforeEntry(fsm, scene, fly, state, extra);
                                if (state == "Shift") {
                                    phase.Value = !phase.Value;
                                }
                            }

                            if (phase.Value != returning || destination != expected) {
                                throw new InvalidOperationException($"Patrol phase changed on restoring {state}.");
                            }
                        }

                        for (var step = 1; step <= 3; step++) {
                            phase.Value = !phase.Value;
                            var branch = phase.Value ? pick.isTrue.Name : pick.isFalse.Name;
                            var next = (SetGameObject) fsm.GetState(branch == "START" ? "Start" : "Patrol")!.Actions[0];
                            destination = next.gameObject!.Name;
                            expected = expected == "Patrol Point" ? "Start Point" : "Patrol Point";
                            if (destination != expected) {
                                throw new InvalidOperationException("The next patrol must agree after joining mid-flight.");
                            }
                        }
                    }
                }
            }

            phase.Value = true;
            PatrolSnapshot.BeforeEntry(fsm, scene, fly, "Shift", ["Destination"]);
            flip.Enabled = false;
            if (!phase.Value || PatrolSnapshot.ExtraValues(fsm, scene, fly) != null) {
                throw new InvalidOperationException("A missing phase or disabled flip must not be synthesized.");
            }

            flip.Enabled = true;
            pick.isTrue = new("PATROL");
            if (PatrolSnapshot.ExtraValues(fsm, scene, fly) != null) {
                throw new InvalidOperationException("A different selector must retain its own behavior.");
            }
            Console.WriteLine("Patrol snapshot passed: both directions, repeated entry, Shift and personal rooms.");
        }
    }
}

namespace HutongGames.PlayMaker {
    internal sealed partial class Fsm {
        public FsmState[] States { get; set; } = [];
        public FsmState? GetState(string name) => Array.Find(States, state => state.Name == name);
    }

    internal sealed class FsmBool(string name) {
        public string Name => name;
        public bool Value { get; set; }
    }

    internal sealed record FsmEvent(string Name) {
        public static FsmEvent Finished { get; } = new("FINISHED");
    }
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed class BoolFlip : FsmStateAction {
        public required FsmBool boolVariable;
    }

    internal sealed class BoolTest : FsmStateAction {
        public required FsmBool boolVariable;
        public required FsmEvent isTrue;
        public required FsmEvent isFalse;
    }
}
