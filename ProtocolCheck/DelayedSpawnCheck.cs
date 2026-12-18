extern alias production;

using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Save;
using FsmRollCounts = production::SSMP.Game.Client.Save.FsmRollCounts;
using SharedDice = production::SSMP.Game.Client.Save.SharedDice;
using ThrownThings = production::SSMP.Game.Client.Save.ThrownThings;

namespace ProtocolCheck {
    internal static class DelayedSpawnCheck {
        internal static void Run() {
            var fixedDelay = new SpawnObjectFromGlobalPoolDelay(0.02f, 0.02f);
            var disabled = new SpawnObjectFromGlobalPoolDelay(0f, 0.25f) { Enabled = false };
            var unset = new SpawnObjectFromGlobalPoolDelay(0f, 0.25f);
            unset.delayMax.IsNone = true;
            var first = new SpawnObjectFromGlobalPoolDelay(0f, 0.25f);
            FsmStateAction[] actions = [new(), disabled, fixedDelay, unset, first];
            if (Array.Find(actions, DelayedSpawn.IsRandom) != first) {
                throw new InvalidOperationException("Only an enabled random delay can start a volley.");
            }

            var key = SharedDice.Identify("Spinner Boss", "Control", "Ptn All", 0);
            var host = new Dictionary<int, int>();
            var guest = new Dictionary<int, int>();
            var previous = new HashSet<int>();
            for (var volley = 0; volley < 3; volley++) {
                var entry = FsmRollCounts.Encode(host);
                var seeds = CheckVolley(host, volley);
                var snapshot = FsmRollCounts.AtStateEntry([key], entry, FsmRollCounts.Encode(host));
                FsmRollCounts.RestoreSnapshot(guest, [], null, snapshot);
                if (!seeds.SequenceEqual(CheckVolley(guest, volley)) || seeds.Distinct().Count() != 14 ||
                    previous.Overlaps(seeds)) {
                    throw new InvalidOperationException("Each column needs a repeatable seed per volley.");
                }
                previous.UnionWith(seeds);
                FsmRollCounts.RestoreSnapshot(guest, [], [key], snapshot);
                if (guest[key] != volley + 1 || guest.Count != 1) {
                    throw new InvalidOperationException("A repeated snapshot must not restart a played volley.");
                }
            }

            const string slash = "spawned Spinner_vertical_slash_long_new/blade/hero_damager";
            const string shrine = "Belltown_Shrine";
            var columns = new[] { 55f, 57f, 59f, 61f, 63f, 65f, 67f };
            var pairs = columns.Select(x => DelayedSpawn.PairKey(shrine, slash, x)).ToHashSet();
            if (pairs.Count != 7 || !pairs.SetEquals(Enumerable.Reverse(columns).Select(x =>
                    DelayedSpawn.PairKey(shrine, slash, x))) ||
                pairs.Contains(DelayedSpawn.PairKey(shrine, slash, 61.5f)) ||
                DelayedSpawn.PairKey("Other", slash, 55f) != slash ||
                DelayedSpawn.PairKey(shrine, "other", 55f) != "other") {
                throw new InvalidOperationException("Slash pairing must follow the spawn column, not activation order.");
            }

            const string cannon = "spawned Pirate Cannonball FlareDrop/";
            foreach (var name in new[] { cannon, cannon + "Explosion/Lava_Rock_Explode0001/Hero Damager" }) {
                float Score(float time, float x, string scene = "Bay_Treasure_Island") =>
                    DelayedSpawn.PairScore(scene, name, time, x - 301f, 3f);
                if (Score(.063f, 301.05f) >= Score(.021f, 277.09f) ||
                    Score(.195f, 301.05f) <= Score(.021f, 277.09f) ||
                    !float.IsFinite(Score(.021f, 277.09f)) || Score(.021f, 277.09f, "Other") != .021f) {
                    throw new InvalidOperationException("A nearby volley must not swap columns or hide a lone mismatch.");
                }
            }
            Console.WriteLine("Delayed spawn passed: fixed delays, per-volley counts, room snapshots and volley pairing.");

            int[] CheckVolley(Dictionary<int, int> counts, int expected) {
                var result = new int[14];
                for (var i = 0; i < 14; i++) {
                    var round = DelayedSpawn.Round(counts, key, i == 0);
                    if (round != expected) {
                        throw new InvalidOperationException("All fourteen slots must use the same volley number.");
                    }
                    var slot = SharedDice.Identify("Spinner Boss", "Control", "Ptn All", i);
                    result[i] = ThrownThings.Seed("Belltown_Shrine/Spinner Boss", slot, round);
                }
                return result;
            }
        }
    }
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed class SpawnObjectFromGlobalPoolDelay(float min, float max) : FsmStateAction {
        internal sealed class Delay(float value) {
            public float Value { get; } = value;
            public bool IsNone { get; set; }
        }

        public Delay delayMin = new(min);
        public Delay delayMax = new(max);
    }
}
