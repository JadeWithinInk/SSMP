extern alias production;

using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Save;
using UnityEngine;
using ActionRegistry = production::SSMP.Game.Client.Entity.Action.ActionRegistry;

namespace ProtocolCheck {
    internal static class AimSpreadCheck {
        internal static void Run() {
            if (!ActionRegistry.TargetedFsmActionTypes.Contains(nameof(FireAtTarget)) ||
                !ActionRegistry.TargetedFsmActionTypes.Contains("DistanceWalkV2")) {
                throw new InvalidOperationException("Both aiming and walking must use the approved target.");
            }

            var owner = new GameObject { AimBody = new Rigidbody2D() };
            var aim = new FireAtTarget {
                Fsm = owner.AddMachine("Control").Fsm,
                gameObject = new(owner),
                target = new(new GameObject()),
                spread = new() { Value = 0.5f }
            };
            Check(true, "Bone Circler attack");
            aim.spread.Value = 2f;
            Check(true, "Roachfeeder flit");
            aim.gameObject.Value = new GameObject();
            Check(false, "a different object is fired");
            aim.gameObject.Value = owner;
            aim.everyFrame = true;
            Check(false, "continuous steering");
            aim.everyFrame = false;
            aim.spread.Value = 0f;
            Check(false, "no scatter");
            aim.spread.Value = 2f;
            aim.spread.IsNone = true;
            Check(false, "unset scatter");
            aim.spread.IsNone = false;
            aim.target.Value = null;
            Check(false, "unresolved target");
            aim.target.Value = new GameObject();
            owner.AimBody = null;
            Check(false, "no body to move");

            void Check(bool expected, string reason) {
                if (AimSpread.RollsForSelf(aim) != expected) {
                    throw new InvalidOperationException($"Unexpected direction roll for {reason}.");
                }
            }
        }
    }
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed class FireAtTarget : FsmStateAction {
        internal sealed class Spread {
            public bool IsNone;
            public float Value;
        }

        public bool everyFrame;
        public required FsmOwnerDefault gameObject;
        public required FsmOwnerDefault target;
        public required Spread spread;
    }
}

namespace UnityEngine {
    internal sealed class Rigidbody2D {
        public Vector2 position { get; set; }
        public Vector2 linearVelocity { get; set; }
    }

    internal sealed partial class GameObject {
        internal GameObject? CreatureOwner { get; set; }
        internal DamageHero? DamageSource { get; set; }
        internal EnemyBullet? Bullet { get; set; }
        internal Rigidbody2D? AimBody;
        public bool TryGetComponent<T>(out T result) where T : class {
            result = (typeof(T) == typeof(HealthManager) ? Health as T
                : typeof(T) == typeof(DamageHero) ? DamageSource as T
                : typeof(T) == typeof(EnemyBullet) ? Bullet as T
                : typeof(T) == typeof(FireballProjectile) ? Fireball as T
                : typeof(T) == typeof(BlackThreadState) ? Thread as T : AimBody as T)!;
            return result != null;
        }
    }
}
