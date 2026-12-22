extern alias production;

using SSMP.Game.Client.Save;
using UnityEngine;
using static SSMP.Game.Client.Save.ThrownThings;
using Dice = UnityEngine.Random;

internal sealed class EnemyBullet {
    internal float scaleMin = 1.35f;
    internal float scaleMax = 1.45f;
    internal float scale;
    internal bool isActiveAndEnabled = true;
    internal bool active = true;
    internal bool dontAffectScale;
    internal bool heroBullet;
}

namespace UnityEngine {
    internal static class Random {
        internal static int state { get; set; }
        internal static bool Fail { get; set; }
        internal static void InitState(int seed) => state = seed;
        internal static float Range(float min, float max) {
            state = unchecked(state * 1664525 + 1013904223);
            if (Fail) throw new InvalidOperationException("Injected size failure.");
            return min + (max - min) * ((uint) state / (float) uint.MaxValue);
        }
    }
}

namespace SSMP.Game.Client.Save {
    internal sealed class ThrownMark(GameObject owner, string key) {
        internal GameObject gameObject => owner;
        internal string? Key = key;
    }

    internal static partial class ThrownThings {
        private static int Seed(string key, int roller, int times) =>
            production::SSMP.Game.Client.Save.ThrownThings.Seed(key, roller, times);

        internal static string? ActivateForTest(GameObject instance, out GameObject? target) =>
            TakeName(instance, out target);
    }
}

namespace ProtocolCheck {
    internal static class ProjectilePoolCheck {
        internal static void Run() {
            var failures = new List<string>();
            var prefab = new GameObject { TestName = "Shot" };
            var instance = new GameObject { TestName = "Shot(Clone)" };
            var target = new GameObject();
            var other = new GameObject { TestName = "Shot" };
            const string prefix = "o.12345678.0000002a.abcd1234.";

            void Check(bool condition, string message) {
                if (!condition) failures.Add(message);
            }

            foreach (var cold in new[] { false, true }) {
                var counts = new Dictionary<int, int>();
                var source = new ThrowSource(0x12345678, 42, 0xabcd1234, counts);
                string? Spawn(bool createPool) {
                    using var pool = new PoolScope(prefab);
                    using var pending = ExpectOwnThrow(source, prefab, target);
                    if (createPool) return Spawn(false);
                    var key = ActivateForTest(instance, out var aimedAt);
                    Check(aimedAt == target, "Shot lost its target.");
                    Check(ActivateForTest(instance, out _) == null, "One pending shot claimed a second activation.");
                    return key;
                }
                var keys = new[] { Spawn(cold), Spawn(false), Spawn(false) };
                Check(keys.SequenceEqual([prefix + "0/Shot", prefix + "1/Shot", prefix + "2/Shot"]) &&
                      counts[42] == 3, $"Cold={cold} got {string.Join(", ", keys)}");
            }

            var issued = new Dictionary<int, int>();
            var own = new ThrowSource(0x12345678, 42, 0xabcd1234, issued);
            using (ExpectOwnThrow(own, prefab, target)) {
                Check(ActivateForTest(new GameObject { TestName = "Smoke(Clone)" }, out _) == null,
                    "Unrelated activation claimed a shot.");
            }
            Check(issued.Count == 0, "Unmatched spawn consumed an identifier.");

            try {
                using var pending = ExpectOwnThrow(own, prefab, null);
                throw new OperationCanceledException();
            } catch (OperationCanceledException) {
                Check(ActivateForTest(instance, out _) == null && issued.Count == 0,
                    "Cancelled spawn leaked or consumed an identifier.");
            }

            var child = new ThrowSource(0x12345678, 43, 0xabcd1234, issued);
            using (ExpectOwnThrow(own, prefab, target)) {
                using (new PoolScope(other))
                using (ExpectOwnThrow(child, other, other)) {
                    Check(ActivateForTest(instance, out var aimedAt) == "o.12345678.0000002b.abcd1234.0/Shot" &&
                          aimedAt == other, "Named nested shot changed.");
                }
                Check(ActivateForTest(instance, out var restored) == prefix + "0/Shot" && restored == target,
                    "Outer shot was not restored.");
            }

            var series = new Series("o.run", target);
            var round = new RoundThrows(31);
            using (ExpectSeries(series, prefab)) {
                Check(ActivateForTest(instance, out _) == "o.run.0", "Series skipped the first shot.");
                using (ExpectRoundThrow(round, other)) {
                    Check(ActivateForTest(instance, out _) == "m.1f/Shot#0", "Nested room shot changed.");
                }
                Check(ActivateForTest(instance, out _) == "o.run.1", "Room shot advanced the volley.");
            }
            Check(ActivateForTest(instance, out _) == null, "Finished series still claiming pool activations.");

            var nested = new Series("o.nested", target);
            using (ExpectSeries(nested, prefab)) {
                void UnrelatedSpawn(GameObject source) {
                    using var pool = new PoolScope(source);
                    var activation = new GameObject { TestName = source.name + "(Clone)" };
                    Check(ActivateForTest(activation, out _) == null, "Same-named unrelated prefab claimed a volley shot.");
                }
                UnrelatedSpawn(other);
                using (new PoolScope(prefab)) {
                    Check(ActivateForTest(instance, out _) == "o.nested.0", "Outer volley lost its index.");
                }
            }

            var immediate = new ThrowSource(0x12345678, 42, 0xabcd1234, new Dictionary<int, int>());
            Check(immediate.NextKey() == prefix + "0" && immediate.NextIndex() == 1,
                "Immediate summon or run no longer consumes one index.");
            CheckSize(failures);
            if (failures.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            Console.WriteLine("Projectile pool passed: cold start, reuse, nesting, size, first frame and random state.");
        }

        private static void CheckSize(List<string> failures) {
            var saved = Dice.state;
            try {
                foreach (var (min, max) in new[] { (1.35f, 1.45f), (0.8f, 0.85f), (0.9f, 1.2f) }) {
                    var first = Fire(failures, 0, 13, min, max, true);
                    var reused = Fire(failures, 0, 1337, min, max, false);
                    var next = Fire(failures, 1, 13, min, max, true);
                    if (first != reused || first < min || first > max || next == first) {
                        failures.Add($"Different sizes for one shot or unchanged across shots: {first}, {reused}, {next}");
                    }
                }
                foreach (var mode in new[] { "fixed", "animation", "hero", "disabled", "spent", "unmarked", "parent",
                             "replaced", "recycled" }) {
                    Fire(failures, 0, 37, 0.9f, 1.2f, false, mode);
                }
                SameFrameReuse();
                FailuresDuringActivation();
            } finally {
                Dice.state = saved;
            }
        }

        private static void FailuresDuringActivation() {
            var prefab = new GameObject { TestName = "Shot" };
            var bullet = new EnemyBullet { scale = 1.4f };
            var shot = new GameObject { TestName = "Shot(Clone)", Bullet = bullet };
            using var pending = ExpectOwnThrow(new ThrowSource(2, 3, 4, new()), prefab, null);
            var mark = new ThrownMark(shot, ActivateForTest(shot, out _)!);
            var calls = 0;
            try {
                Activate((_, _) => {
                    calls++;
                    Dice.state = 127;
                    Dice.Fail = true;
                }, shot, false, mark);
            } finally {
                Dice.Fail = false;
            }
            if (calls != 1 || Dice.state != 127 || bullet.scale != 1.4f) {
                throw new InvalidOperationException("Size failure disrupted native activation.");
            }
            try {
                Activate((_, _) => throw new OperationCanceledException(), shot, false, mark);
                throw new InvalidOperationException("Native exception was swallowed.");
            } catch (OperationCanceledException) {
                if (Dice.state != 127) throw new InvalidOperationException("Native cancellation changed the dice.");
            }
        }

        private static void SameFrameReuse() {
            var first = new GameObject { TestName = "Shot" };
            var next = new GameObject { TestName = "Shot" };
            next.transform.localScale = new Vector3(0.75f, 1.25f, 4);
            var bullet = new EnemyBullet();
            var instance = new GameObject { TestName = "Shot(Clone)", Bullet = bullet };
            instance.transform.localScale = new Vector3(2, 3, 8);
            var source = new ThrowSource(2, 3, 4, new());
            using var outer = ExpectOwnThrow(source, first, null);
            var mark = new ThrownMark(instance, ActivateForTest(instance, out _)!);
            float secondSize = 0f;
            Activate((_, _) => {
                using var scope = new PoolScope(next);
                using var inner = ExpectOwnThrow(source, next, null);
                mark.Key = ActivateForTest(instance, out _);
                Activate((_, active) => {
                    if (!active) throw new InvalidOperationException("Lost active reuse flag.");
                }, instance, true, mark);
                secondSize = bullet.scale;
            }, instance, false, mark);
            if (mark.Key != "o.00000002.00000003.00000004.1/Shot" || secondSize < bullet.scaleMin ||
                bullet.scale != secondSize || !instance.transform.localScale.Equals(new Vector3(0.75f, 1.25f, 8))) {
                throw new InvalidOperationException("An earlier activation overwrote a recycled shot.");
            }
        }

        private static float Fire(
            List<string> failures, int number, int seed, float min, float max, bool created, string mode = "named"
        ) {
            var prefab = new GameObject { TestName = "Shot" };
            var bullet = new EnemyBullet {
                scaleMin = min, scaleMax = mode == "fixed" ? min : max,
                heroBullet = mode == "hero", dontAffectScale = mode == "animation",
                isActiveAndEnabled = mode != "disabled", active = mode != "spent"
            };
            var shot = new GameObject { TestName = "Shot(Clone)", Bullet = bullet };
            var prior = created ? new Vector3(1, 1, 2) : new Vector3(1.9f, 0.4f, 2);
            shot.transform.localScale = prior;
            using var pending = ExpectOwnThrow(new ThrowSource(2, 3, 4, new() { [3] = number }), prefab, null);
            var key = ActivateForTest(shot, out _)!;
            var mark = new ThrownMark(mode == "parent" ? prefab : shot, key);
            Dice.InitState(seed);
            var original = Dice.Range(min, bullet.scaleMax);
            var expectedState = Dice.state;
            Dice.InitState(seed);
            if (created) bullet.scale = Dice.Range(min, bullet.scaleMax);
            var calls = 0;
            Activate((instance, alreadyActive) => {
                calls++;
                if (instance != shot || alreadyActive) throw new InvalidOperationException("Activation arguments changed.");
                if (!created) bullet.scale = Dice.Range(min, bullet.scaleMax);
                if (mode == "replaced") mark.Key = "another shot";
                if (mode == "recycled") mark.Key = null;
            }, shot, false, mode == "unmarked" ? null : mark);
            if (calls != 1 || Dice.state != expectedState) throw new InvalidOperationException("Native draw changed.");
            var scale = shot.transform.localScale;
            if (mode == "named") {
                if (scale.x != 1 || scale.y != 1 || scale.z != 2) {
                    failures.Add("Activation inherited the previous impact size.");
                }
            } else if (bullet.scale != original || !scale.Equals(prior)) {
                throw new InvalidOperationException($"Unexpected size correction for {mode}.");
            }
            return bullet.scale;
        }
    }
}
