using UnityEngine;

internal sealed class DamageEnemies(GameObject attack) {
    public GameObject gameObject => attack;
    public Transform transform => attack.transform;
    public bool started;
    public bool sourceIsHero;
}

namespace SSMP.Util {
    internal static class RemoteAttackComponent {
        internal static GameObject? Copy { get; set; }
        public static bool IsRemoteAttack(GameObject candidate) => Copy == candidate;
    }
}

namespace SSMP.Game.Client.Save {
    internal partial class CoopHits {
        internal static bool UsedRemotePath { get; private set; }

        internal bool RunDamageHook(Func<DamageEnemies, GameObject, bool, bool> orig, DamageEnemies attack,
            GameObject target, bool first) {
            UsedRemotePath = false;
            return OnDoDamage(orig, attack, target, first);
        }

        private static bool DoRemoteDamage(Func<DamageEnemies, GameObject, bool, bool> orig, DamageEnemies attack,
            GameObject target, bool first, HeroController hero) {
            UsedRemotePath = true;
            return orig(attack, target, first);
        }
    }
}

namespace ProtocolCheck {
    using SSMP.Game.Client.Save;
    using SSMP.Util;

    internal static class FirstHitSourceCheck {
        public static void Run() {
            var player = new GameObject();
            var target = new GameObject();
            var attack = new DamageEnemies(new GameObject());
            var weapon = new GameObject();
            weapon.transform.parent = player.transform;
            HeroController.instance = new HeroController(player);
            var hits = new CoopHits();

            void Hit(bool expectHero, bool remote = false, bool first = true) {
                var calls = 0;
                var tracked = 0;
                hits.TrackNail = (source, part) => {
                    if (source != attack || part != target || calls != 0) {
                        throw new InvalidOperationException("The nail approach was sampled too late or on a different hit.");
                    }
                    tracked++;
                };
                var result = hits.RunDamageHook((damager, victim, firstHit) => {
                    calls++;
                    if (damager != attack || victim != target || firstHit != first || damager.sourceIsHero != expectHero) {
                        throw new InvalidOperationException($"Wrong damage callback inputs: first={firstHit}, " +
                            $"sourceIsHero={damager.sourceIsHero}, expected={expectHero}");
                    }
                    return !firstHit;
                }, attack, target, first);
                if (calls != 1 || result != !first || CoopHits.UsedRemotePath != remote) {
                    throw new InvalidOperationException("Damage must visit the correct original handler exactly once");
                }
                if (tracked != (remote || HeroController.instance == null ? 0 : 1)) {
                    throw new InvalidOperationException("Nail tracking missed a local hit or used a remote copy.");
                }
            }

            try {
                attack.transform.parent = weapon.transform;
                Hit(true);
                attack.transform.parent = null;
                Hit(false, first: false);
                attack.transform.parent = weapon.transform;
                var failure = new InvalidOperationException();
                try {
                    hits.TrackNail = null;
                    hits.RunDamageHook((_, _, _) => throw failure, attack, target, true);
                    throw new InvalidOperationException("Damage callback failure was swallowed");
                } catch (InvalidOperationException e) when (e == failure) {
                    if (attack.sourceIsHero) {
                        throw new InvalidOperationException("Temporary ownership survived a failed hit");
                    }
                }
                attack.started = true;
                attack.sourceIsHero = true;
                Hit(true, first: false);
                attack.sourceIsHero = false;
                Hit(false);

                attack.started = false;
                RemoteAttackComponent.Copy = attack.gameObject;
                Hit(false, remote: true);
                RemoteAttackComponent.Copy = null;
                attack.transform.parent = null;
                Hit(false);

                HeroController.instance = null;
                attack.transform.parent = weapon.transform;
                Hit(false);
            } finally {
                HeroController.instance = null;
                RemoteAttackComponent.Copy = null;
            }

            Console.WriteLine("First-hit ownership passed: early local hit, initialized attacks, remote copy and environment.");
        }
    }
}
