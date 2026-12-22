extern alias production;

using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Save;
using AttackCheck = production::SSMP.Game.Client.Save.CoopAttackCheck;
using FsmRollCounts = production::SSMP.Game.Client.Save.FsmRollCounts;
using SharedDice = production::SSMP.Game.Client.Save.SharedDice;
using ThrownThings = production::SSMP.Game.Client.Save.ThrownThings;

namespace ProtocolCheck {
    internal static class DelayedSpawnCheck {
        internal static void Run() {
            ProjectilePoolCheck.Run();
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
            CheckAttackBatches();
            Console.WriteLine("Delayed spawn passed: fixed delays, per-volley counts, room snapshots, volley pairing and attack batches.");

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

        private static void CheckAttackBatches() {
            var game = new AttackCheck.MemberGame();
            var visit = new AttackCheck.BatchCoverage();
            if (!game.Take(17, 1, 0, .1f, 20) || game.Take(17, 1, 0, .2f, 300) ||
                game.Diagnostic.Ready || game.Diagnostic.Offset != .1f || game.Diagnostic.RoundTrip != 20 ||
                !game.Combat.Ready || game.Combat.RoundTrip != 300) {
                throw new InvalidOperationException("Diagnostic duplicates cannot change combat's arrival sampling.");
            }

            visit.Record(0, 1, 0);
            visit.Record(2, 3, 0);
            visit.Record(3, 4, 0);
            if (visit.Covers(1.5f, .6f) || visit.Covers(2.5f, .6f) || visit.Covers(2.625f, .625f) ||
                !visit.Covers(3, .6f) || visit.Covers(12.625f, .625f, 10)) {
                throw new InvalidOperationException("Leave local attacks near a missing batch available for pairing.");
            }

            if (!game.Take(17, 3, 2, .2f, 40) || !game.MissingBefore(3, 1.9f, .62f, 0) ||
                !game.MissingBefore(3, 2.4f, .62f, 0) || game.MissingBefore(3, 2.8f, .62f, 0) ||
                !game.MissingBefore(3, 2.4f, .62f, 2.1f) || game.MissingBefore(3, 2.4f, .62f, 2.11f) ||
                game.MissingBefore(1, .45f, .62f, 0)) {
                throw new InvalidOperationException("Batch 3 must not claim a candidate still available to batch 2.");
            }
            if (!game.Take(17, 2, 1, 1.2f, 30) || game.Take(17, 2, 1, 2, 90) ||
                game.MissingBefore(3, 1.9f, .62f, 0) || game.Diagnostic.RoundTrip != 40 ||
                game.Combat.RoundTrip != 90 || game.Diagnostic.Offset != .1f) {
                throw new InvalidOperationException("A late batch counts once without replacing the newest RTT.");
            }
            visit.Record(1, 2, 0);
            if (!visit.Covers(1.5f, .6f) || !visit.Covers(2.5f, .6f) || !visit.Covers(12.625f, .625f, 10)) {
                throw new InvalidOperationException("The missing batch must join the coverage on both sides.");
            }

            var next = new AttackCheck.BatchCoverage();
            next.Record(2, 3, 0);
            next.Record(0, 1, 0);
            next.Record(1, 2, 1);
            if (next.Covers(1.5f, .6f) || next.Covers(.5f, .6f) || next.Dropped != 1 || game.Take(17, 3, 2, 0, 0)) {
                throw new InvalidOperationException("A new visit has fresh coverage, but cannot replay old batches.");
            }

            foreach (var lateSecond in new[] { false, true }) {
                var capped = new AttackCheck.MemberGame();
                capped.Take(17, 1, 0, 0, 10);
                if (lateSecond) {
                    capped.Take(17, 3, 2, 0, 10);
                }
                capped.Take(17, 2, 1, lateSecond ? 1.15f : 0, 10, truncatedEnd: 2);
                if (!lateSecond) {
                    capped.Take(17, 3, 2, 0, 10);
                }
                if (!capped.MissingBefore(3, 1.9f, .62f, 0) || !capped.MissingBefore(3, 2.4f, .62f, 0) ||
                    !capped.MissingBefore(3, 2.625f, .625f, 0) || capped.MissingBefore(3, 2.626f, .625f, 0) ||
                    capped.MissingBefore(2, 1.55f, .62f, 0)) {
                    throw new InvalidOperationException("A truncated predecessor can hide the competing 101st attack.");
                }
            }

            game.Names[1] = "Spike";
            if (!game.Take(18, 1, 0, 2, 50) || game.Names.Count != 0 || game.Take(17, 4, 3, 0, 10) ||
                game.Diagnostic.RunId != 18 || game.Diagnostic.Offset != 2 || game.Diagnostic.Ready ||
                game.Combat.RunId != 17 || game.Combat.Ready) {
                throw new InvalidOperationException("A new run restarts the sequence and clock only once.");
            }
            var wrap = new AttackCheck.MemberGame();
            if (!wrap.Take(19, uint.MaxValue - 1, 0, .2f, 20) || !wrap.Take(19, 0, 2, .3f, 30) ||
                !wrap.MissingBefore(0, 2.4f, .62f, 0) || !wrap.Take(19, uint.MaxValue, 1, .4f, 40) ||
                wrap.MissingBefore(0, 2.4f, .62f, 0) || wrap.Take(19, uint.MaxValue, 1, 0, 0) ||
                wrap.Take(19, uint.MaxValue - 63, 0, 0, 0) || wrap.Diagnostic.RoundTrip != 30 ||
                wrap.Diagnostic.Offset != .2f) {
                throw new InvalidOperationException("Sequence wrap must preserve the recent batches and the clock.");
            }
            var late = new AttackCheck.MemberGame();
            late.Take(20, 1, 0, 2.3f, 10);
            if (late.Diagnostic.Ready) {
                throw new InvalidOperationException("A single delayed arrival must not settle the new visit.");
            }
            late.Take(20, 4, 3, .3f, 10);
            if (!late.Diagnostic.Ready || !late.Diagnostic.BeforeVisit(.95f, 3) ||
                late.Diagnostic.BeforeVisit(2.7f, 3) || AttackCheck.WindowKept(2.7f, .62f, 22.3f) ||
                !AttackCheck.WindowKept(2.625f, .625f, 22)) {
                throw new InvalidOperationException("Recheck the visit and retention boundaries before reporting.");
            }
            if (AttackCheck.Expired(1.9f, 21.95f, local: true) || AttackCheck.Expired(2.119f, 21.95f, local: false) ||
                !AttackCheck.Expired(2.119f, 22.18f, local: false) || AttackCheck.Expired(1.5f, 21.5f, local: false) ||
                AttackCheck.Expired(1.901f, 24, local: true) || !AttackCheck.Expired(1.899f, 24, local: true)) {
                throw new InvalidOperationException("A late batch must retain its earlier candidate for one extra window.");
            }
            if (!AttackCheck.LagSummary(0, 0).Contains("unknown") || AttackCheck.LagSummary(0, 0).Contains("0 ms") ||
                !AttackCheck.LagSummary(1, 0).Contains("0 ms")) {
                throw new InvalidOperationException("Only a matched pair can establish zero lag.");
            }
            if (AttackCheck.CanPair(1.9f, 4, .62f, [(1, 2)], null) ||
                AttackCheck.CanPair(2.625f, 4, .625f, [(1, 2)], null) ||
                AttackCheck.CanPair(1.9f, 4, .62f, [], 2) ||
                !AttackCheck.CanPair(2.626f, 4, .625f, [(1, 2)], null)) {
                throw new InvalidOperationException("A local cutoff must not shift an attack onto the next volley.");
            }
            if (!AttackCheck.CanPair(2.119f, 21.95f, .62f, [], null) ||
                AttackCheck.CanPair(1.9f, 21.95f, .62f, [], null) ||
                AttackCheck.ForgetRemote(1.9f, 21.95f, false) || !AttackCheck.ForgetRemote(1.9f, 21.95f, true) ||
                !AttackCheck.ForgetRemote(1.9f, 26.11f, false)) {
                throw new InvalidOperationException("Only an actual expired competitor can reserve the earlier candidate.");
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
