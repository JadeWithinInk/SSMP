using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Save;
using UnityEngine;

namespace UnityEngine {
    internal sealed partial class GameObject {
        internal DamageHero? InactiveDamage { get; init; }
        internal T? GetComponentInChildren<T>(bool includeInactive) where T : class =>
            includeInactive ? InactiveDamage as T : null;
    }
}

namespace HutongGames.PlayMaker.Actions {
    internal abstract class TestThrow(float period, float delay = 0) : FsmStateAction {
        public FsmFloat frequency = new("", false) { Value = period };
        public FsmFloat startDelay = new("", false) { Value = delay };
        public FsmGameObject gameObject = new("") { Value = new GameObject { InactiveDamage = new DamageHero() } };
        public float delayTimer;
        public float timer;
        internal bool Shared = true;
        internal bool Room;
        internal int Seeds;
        internal int Updates;
        internal double Elapsed;
        internal readonly List<double> Times = [];

        internal void Enter(Wait? wait, bool exits = true) {
            var exit = this is SpawnObjectFromGlobalPoolOverTimeV2 ? new FsmEvent("WAIT") : FsmEvent.Finished;
            if (wait != null) wait.finishEvent = exit;
            FsmStateAction[] actions = wait == null ? [this] : WaitFirst ? [wait, this] : [this, wait];
            State = new FsmState("Attack", actions) {
                RealStartTime = (State?.RealStartTime ?? 0) + 1,
                Transitions = exits ? [new FsmTransition("Recover", exit.Name)] : []
            };
            Fsm ??= new Fsm { GameObject = new GameObject() };
            delayTimer = startDelay.Value;
            if (this is SpawnObjectFromGlobalPoolOverTime) timer = 0;
            Elapsed = 0;
            Updates = 0;
            Times.Clear();
        }

        internal bool WaitFirst { get; init; }

        internal static void NativeUpdate(FsmStateAction action) {
            var self = (TestThrow) action;
            self.Updates++;
            if (self.delayTimer > 0) {
                self.delayTimer -= Time.deltaTime;
                return;
            }

            self.timer += Time.deltaTime;
            if (self.timer < self.frequency.Value) return;
            self.timer = self is SpawnObjectFromGlobalPoolOverTime ? self.timer - self.frequency.Value : 0f;
            self.Times.Add(self.Elapsed);
        }
    }

    internal sealed class FlingObjectsFromGlobalPoolTime(float period) : TestThrow(period);
    internal sealed class FlingObjectsFromGlobalPoolVelTime(float period, float delay) : TestThrow(period, delay);
    internal sealed class SpawnObjectFromGlobalPoolOverTimeV2(float period) : TestThrow(period);
    internal sealed class SpawnObjectFromGlobalPoolOverTime(float period) : TestThrow(period);
}

namespace SSMP.Game.Client.Save {
    internal static partial class ThrownThings {
        internal sealed record Series(string Key, GameObject? Target);
    }

    internal static partial class SharedDice {
        internal static int? NextSeedByName(FsmStateAction action) =>
            action is TestThrow { Shared: true, Room: true } t ? ++t.Seeds : null;
        internal static int? NextOwnRunSeed(FsmStateAction action) =>
            action is TestThrow { Shared: true, Room: false } t ? ++t.Seeds : null;
    }

    internal static partial class TimedThrows {
        private sealed partial class Run(int seed, ThrownThings.Series? names, float visit) {
            public readonly float Visit = visit;
            public readonly int Seed = seed;
            public readonly ThrownThings.Series? Names = names;
        }

        internal static void Step(TestThrow action, float delta) {
            action.Elapsed += delta;
            Time.deltaTime = delta;
            var calls = action.Updates;
            OnUpdate(TestThrow.NativeUpdate, action);
            if (action.Updates != calls + 1 || _action != null || Runs.TryGetValue(action, out _) != action.Shared) {
                throw new InvalidOperationException("Unexpected update count, context or stale throw seed.");
            }
        }
    }
}

namespace ProtocolCheck {
    internal static class ThrowCadenceCheck {
        internal static void Run() {
            var before = Time.deltaTime;
            var failures = new List<string>();
            try {
                foreach (var fps in new[] { 30, 50, 60, 64, 75, 120, 144 }) {
                    Check(new FlingObjectsFromGlobalPoolTime(0.1f), fps, 1.5f, failures, 15, 15);
                    Check(new FlingObjectsFromGlobalPoolVelTime(0.2f, 0f), fps, 1.5f, failures, 7, 8);
                    Check(new FlingObjectsFromGlobalPoolVelTime(0.2f, 0.1f), fps, 1.5f, failures, 7, 7);
                    Check(new FlingObjectsFromGlobalPoolVelTime(0.3f, 0.6f) { Room = true, WaitFirst = true },
                        fps, 1.75f, failures, 3, 4, 4);
                    Check(new SpawnObjectFromGlobalPoolOverTimeV2(0.1f) { WaitFirst = true }, fps, 1f, failures, 10, 10);
                    Check(new FlingObjectsFromGlobalPoolTime(0.05f) { WaitFirst = true }, fps, 1f, failures, 20, 20);
                }

                VariableFrames();
                InterruptAndStall();
                CompareAfterStall(() => new FlingObjectsFromGlobalPoolTime(0.1f), 1.5f, 0, 0.201f, failures);
                CompareAfterStall(() => new FlingObjectsFromGlobalPoolVelTime(0.2f, 0f), 1.5f, 0, 0.201f, failures);
                CompareAfterStall(() => new FlingObjectsFromGlobalPoolVelTime(0.2f, 0.1f), 1.5f, 6, 0.201f, failures);
                CompareAfterStall(() => new FlingObjectsFromGlobalPoolVelTime(0.3f, 0.6f), 1.75f, 36, 0.301f, failures);
                EarlyRecovery(0.2f, 0, 1.5f, 7, 8, failures);
                EarlyRecovery(0.3f, 0.6f, 1.75f, 3, 4, failures);
                LateRecovery(failures);
                Exclusions();
            } finally {
                Time.deltaTime = before;
            }

            if (failures.Count != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            Console.WriteLine("Timed throws passed: repeat volleys, staggered lanes, pauses, stalls and native exclusions.");
        }

        private static void Check(TestThrow action, int fps, float duration, List<string> failures, params int[] batches) {
            var delta = 1f / fps;
            var carry = 0d;
            for (var visit = 1; visit <= batches.Length; visit++) {
                var wait = new Wait { time = new(duration) };
                var expected = batches[visit - 1];
                action.Enter(wait);
                while (wait.timer < duration) {
                    if (action.WaitFirst) {
                        wait.timer += delta;
                        wait.Finished = wait.timer >= duration;
                    }
                    TimedThrows.Step(action, delta);
                    if (!action.WaitFirst) wait.timer += delta;
                }

                var wrongTime = action.Times.Where((t, i) => {
                    var due = action.startDelay.Value + (i + 1) * (double) action.frequency.Value - carry;
                    return t + 0.000001 < due || t - due > delta + 0.000001;
                }).Any();
                if (action.Times.Count != expected || wrongTime || action.Seeds != visit) {
                    failures.Add($"{action.GetType().Name} delay={action.startDelay.Value} fps={fps} visit={visit} " +
                                 $"batches={action.Times.Count}/{expected} first={action.Times.FirstOrDefault():F4}");
                }
                carry += duration - action.startDelay.Value - expected * (double) action.frequency.Value;
            }
        }

        private static void VariableFrames() {
            var action = new FlingObjectsFromGlobalPoolTime(0.1f);
            var wait = new Wait { time = new(1.5f) };
            action.Enter(wait);
            float[] steps = [1f / 30, 1f / 144, 1f / 64, 0, 1f / 50, 1f / 60];
            for (var i = 0; wait.timer < 1.5f; i++) {
                var before = action.Times.Count;
                var delta = steps[i % steps.Length];
                TimedThrows.Step(action, delta);
                wait.timer += delta;
                if (action.Times.Count == before) continue;
                var late = action.Elapsed - 0.1 * action.Times.Count;
                if (delta == 0 || late < -0.000001 || late > delta + 0.000001) {
                    throw new InvalidOperationException("A mixed frame or pause moved a shot outside its firing frame.");
                }
            }
            if (action.Times.Count != 15) throw new InvalidOperationException("Mixed frames lost a shot.");
        }

        private static void InterruptAndStall() {
            var action = new FlingObjectsFromGlobalPoolTime(0.1f);
            action.Enter(new Wait { time = new(1.5f) });
            TimedThrows.Step(action, 0.08f);
            action.Enter(new Wait { time = new(1.5f) });
            action.Enter(new Wait { time = new(1.5f) });
            TimedThrows.Step(action, 0.05f);
            if (action.Seeds != 2 || action.Times.Count != 0) throw new InvalidOperationException("Interrupted volley leaked.");
            TimedThrows.Step(action, 0.27f);
            TimedThrows.Step(action, 0);
            TimedThrows.Step(action, 0.09f);
            if (action.Times.Count != 1) throw new InvalidOperationException("Stall doubled a shot or left a backlog.");
            TimedThrows.Step(action, 0.01f);
            if (action.Times.Count != 2) throw new InvalidOperationException("Volley did not resume after a stall.");

            action.Shared = false;
            action.Enter(new Wait { time = new(1.5f) });
            TimedThrows.Step(action, 0.01f);
        }

        private static void CompareAfterStall(
            Func<TestThrow> make, float duration, int frame, float stall, List<string> failures
        ) {
            var steady = make();
            var stalled = make();
            for (var visit = 1; visit <= 7; visit++) {
                Fire(steady, false);
                Fire(stalled, visit == 1);
                if (visit > 1 && !steady.Times.SequenceEqual(stalled.Times)) {
                    failures.Add($"Stall changed visit {visit} of {steady.GetType().Name}, " +
                                 $"first {steady.Times[0]:F4} vs {stalled.Times[0]:F4}");
                }
            }

            void Fire(TestThrow action, bool inject) {
                var wait = new Wait { time = new(duration) };
                action.Enter(wait);
                while (wait.timer < wait.time.Value) {
                    var delta = inject && action.Updates == frame ? stall : 1f / 60;
                    TimedThrows.Step(action, delta);
                    wait.timer += delta;
                }
            }
        }

        private static void EarlyRecovery(
            float period, float delay, float duration, int first, int next, List<string> failures
        ) {
            const float delta = 1f / 64;
            var action = new FlingObjectsFromGlobalPoolVelTime(period, delay);
            action.Enter(new Wait { time = new(duration) });
            for (var i = 0; i < duration * 64 - 1; i++) TimedThrows.Step(action, delta);
            if (action.Times.Count != first) throw new InvalidOperationException("Last planned batch missing.");
            action.Enter(new Wait { time = new(duration) });
            for (var i = 0; i < duration * 64; i++) TimedThrows.Step(action, delta);
            if (action.Times.Count != next) failures.Add($"Early recovery lost carry: {action.Times.Count}/{next}.");

            action = new FlingObjectsFromGlobalPoolVelTime(period, delay);
            action.Enter(new Wait { time = new(duration) });
            while (action.Times.Count < first - 1 && action.Elapsed < duration) TimedThrows.Step(action, delta);
            action.Enter(new Wait { time = new(duration) });
            for (var i = 0; i < duration * 64; i++) TimedThrows.Step(action, delta);
            if (action.Times.Count != first) failures.Add("A cancelled batch was credited to the next volley.");
        }

        private static void LateRecovery(List<string> failures) {
            var action = new FlingObjectsFromGlobalPoolTime(0.1f);
            for (var visit = 0; visit < 2; visit++) {
                action.Enter(new Wait { time = new(1.5f) });
                for (var frame = 0; frame < 109; frame++) TimedThrows.Step(action, 1f / 60);
                if (action.Times.Count != 15) failures.Add($"Extra shots while waiting for recovery: {action.Times.Count}.");
            }

            var unbounded = new FlingObjectsFromGlobalPoolTime(0.1f);
            unbounded.Enter(new Wait { time = new(1.5f) }, exits: false);
            for (var frame = 0; frame < 90; frame++) TimedThrows.Step(unbounded, 1f / 50);
            if (unbounded.Times.Count != 15) failures.Add("Wait without a state exit changed native timing.");
        }

        private static void Exclusions() {
            TestThrow[] cases = [
                new FlingObjectsFromGlobalPoolTime(0.1f) { Shared = false },
                new FlingObjectsFromGlobalPoolTime(0.1f) { frequency = new("Spawn Time") { Value = 0.1f } },
                new FlingObjectsFromGlobalPoolTime(0.1f) { frequency = new("Spawn Time", false) { Value = 0.1f } },
                new FlingObjectsFromGlobalPoolVelTime(0.1f, 0) { startDelay = new("Delay") },
                new FlingObjectsFromGlobalPoolVelTime(0.1f, 0) { startDelay = new("Delay", false) },
                new SpawnObjectFromGlobalPoolOverTime(0.1f)
            ];
            foreach (var action in cases) {
                action.Enter(new Wait { time = new(1.5f) });
                for (var i = 0; i < 76; i++) TimedThrows.Step(action, 0.02f);
                var original = action is SpawnObjectFromGlobalPoolOverTime ? 15 : 12;
                if (action.Times.Count != original) throw new InvalidOperationException("Native cadence changed.");
            }
            Wait?[] waits = [
                null, new() { time = new(1.5f, true) }, new() { time = new(1.5f), realTime = true },
                new() { time = new(1.5f), Enabled = false }, new() { time = new(1.5f, false, "Attack Time") }
            ];
            foreach (var wait in waits) {
                var action = new SpawnObjectFromGlobalPoolOverTimeV2(0.1f);
                action.Enter(wait);
                for (var i = 0; i < 76; i++) TimedThrows.Step(action, 0.02f);
                if (action.Times.Count != 12) throw new InvalidOperationException("Unbounded action was rescheduled.");
            }
            var incomplete = new FlingObjectsFromGlobalPoolTime(0.1f);
            incomplete.Enter(new Wait { time = new(1.5f) });
            incomplete.State.IsInitialized = false;
            TimedThrows.Step(incomplete, 0.02f);

            var visual = new SpawnObjectFromGlobalPoolOverTimeV2(0.05f);
            visual.gameObject.Value = new GameObject { TestName = "Thread Sphere Slash" };
            visual.Enter(new Wait { time = new(0.4f) });
            for (var i = 0; i < 12; i++) TimedThrows.Step(visual, 1f / 30);
            if (visual.Times.Count != 6) throw new InvalidOperationException("Visual-only effect changed cadence.");
        }
    }
}
