using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;

[Flags]
internal enum SpecialTypes {
    Piercer = 4, RapidBullet = 16, RapidBomb = 32, CocoonBreak = 64, Heavy = 128, RapidStorm = 256, SuperJump = 512
}

internal struct HitInstance {
    public AttackTypes AttackType;
    public int NailElement;
    public SpecialTypes SpecialType;
    public int DamageDealt;
    public float Multiplier;
    public bool NonLethal;
}

internal static class IHitResponder {
    internal enum HitResponse { None, DamageEnemy }
    internal static class Response {
        internal const HitResponse None = HitResponse.None;
        internal const HitResponse DamageEnemy = HitResponse.DamageEnemy;
    }
}

internal sealed partial class HealthManager {
    internal bool immuneToNailAttacks;
    internal Action<HitInstance> OnDamage = null!;
    internal void SetImmuneToNailAttacks(bool immune) => immuneToNailAttacks = immune;
    internal void TakeDamage(HitInstance hit) => OnDamage(hit);
}

namespace SSMP.Game.Client.Save {
    internal partial class CoopHits {
        internal static IHitResponder.HitResponse ReplayWound(HealthManager health, HitInstance hit) =>
            TakeAsWound(health, hit);
    }
}

namespace ProtocolCheck {
    internal static class RapidHitCheck {
        internal static void Run() {
            var failures = new List<string>();
            foreach (var (rapid, delay) in new[] {
                         (SpecialTypes.RapidBullet, 150), (SpecialTypes.RapidBomb, 2000), (SpecialTypes.RapidStorm, 600)
                     }) {
                var hit = new HitInstance {
                    SpecialType = rapid | SpecialTypes.Heavy | SpecialTypes.CocoonBreak | SpecialTypes.Piercer,
                    DamageDealt = 12, Multiplier = 1.25f
                };
                foreach (var peers in new[] { 2, 3, 4 }) {
                    foreach (var remoteFirst in new[] { true, false }) {
                        var target = new HealthManager { hp = 500, hasStarted = true };
                        var count = 0;
                        var expires = 0;
                        var time = 0;
                        var local = new List<int>();
                        CoopHitUpdate? replay = null;
                        target.OnDamage = value => {
                            if ((value.SpecialType & rapid) != 0) {
                                count = time >= expires ? 1 : count + 1;
                                expires = time + delay;
                            }
                            if (replay != null) {
                                target.hp -= OwnLosses.Take(target, replay.Took, replay.Sets);
                            } else {
                                local.Add(count);
                                OwnLosses.Lose(target, value.DamageDealt);
                                target.hp -= value.DamageDealt;
                            }
                        };
                        void Others() {
                            for (ushort player = 1; player < peers; player++) {
                                replay = new CoopHitUpdate { PlayerId = player, Took = 7 };
                                CoopHits.ReplayWound(target, hit);
                            }
                            replay = null;
                        }
                        if (remoteFirst) Others();
                        target.TakeDamage(hit);
                        if (!remoteFirst) Others();
                        time = delay / 2;
                        target.TakeDamage(hit);
                        time += delay - 20;
                        replay = new CoopHitUpdate { PlayerId = 1, Took = 0 };
                        CoopHits.ReplayWound(target, hit);
                        replay = null;
                        time += 40;
                        target.TakeDamage(hit);
                        if (!local.SequenceEqual([1, 2, 1]) || target.hp != 500 - 36 - (peers - 1) * 7) {
                            failures.Add($"{rapid} players={peers} remoteFirst={remoteFirst}: [{string.Join(",", local)}], hp={target.hp}");
                        }
                    }
                }
            }
            CheckFlags(failures);
            if (failures.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            Console.WriteLine("Rapid attacks passed: per-player counts, timer expiry, shared HP and replay flags.");
        }

        private static void CheckFlags(List<string> failures) {
            foreach (var mode in new[] { "shared", "personal", "untracked", "dead", "nested" }) {
                var target = new HealthManager { hp = 80, isDead = mode == "dead", immuneToNailAttacks = true };
                target.gameObject.Personal = mode == "personal";
                target.gameObject.Untracked = mode == "untracked";
                const SpecialTypes others = SpecialTypes.Piercer | SpecialTypes.CocoonBreak | SpecialTypes.Heavy |
                                            SpecialTypes.SuperJump | (SpecialTypes) 4096;
                const SpecialTypes all = others | SpecialTypes.RapidBullet | SpecialTypes.RapidBomb | SpecialTypes.RapidStorm;
                var hit = new HitInstance { SpecialType = all, DamageDealt = 12, Multiplier = 1.25f, NonLethal = true };
                var seen = new List<HitInstance>();
                target.OnDamage = value => {
                    seen.Add(value);
                    if (mode == "nested" && seen.Count == 1) target.TakeDamage(hit);
                };
                var response = CoopHits.ReplayWound(target, hit);
                if (!target.immuneToNailAttacks || !hit.NonLethal || hit.SpecialType != all) {
                    failures.Add($"{mode} changed the caller or its guard.");
                }
                if (mode == "dead") {
                    if (seen.Count != 0 || response != IHitResponder.Response.None) failures.Add("Dead target replayed.");
                    continue;
                }
                var shared = mode is "shared" or "nested";
                if (response != IHitResponder.Response.DamageEnemy || seen.Count != (mode == "nested" ? 2 : 1) ||
                    seen[0].SpecialType != (shared ? others : all) || seen[0].NonLethal == shared ||
                    seen[0].DamageDealt != 12 || seen[0].Multiplier != 1.25f ||
                    mode == "nested" && seen[1].SpecialType != all) failures.Add($"{mode} flags or damage changed incorrectly.");
            }
        }
    }
}
