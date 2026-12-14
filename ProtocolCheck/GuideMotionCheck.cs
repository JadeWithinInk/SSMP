using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Save;
using UnityEngine;

namespace ProtocolCheck {
    internal static class GuideMotionCheck {
        internal static void Run() {
            var head = new GameObject();
            var root = new GameObject();
            var fsm = head.AddMachine("Keep Hero Away From Head").Fsm;
            var guide = new GameObject();
            var clamp = new ClampPosition { gameObject = new(guide) };
            FsmState[] states = [
                new("Idle", new CheckAlertRange()),
                new("Pos Guide", new SetPosition2D { GameObject = new(guide) },
                    new TranslateRandom { gameObject = new(guide) }, clamp,
                    new RandomlyFlipScale { gameObject = new(guide) }),
                new("Set Heatseeker Type", new GetFsmBool()),
                new("Spawn Storm", new SpawnObjectFromGlobalPool())
            ];
            HashSet<string> watching = [nameof(CheckAlertRange), nameof(SpawnObjectFromGlobalPool)];
            var moves = GuideMotion.Find(states, watching);
            if (moves is not { Length: 4 } || !GuideMotion.OnlyExternal(fsm, moves, root)) {
                throw new InvalidOperationException("A projectile guide must not move the boss head.");
            }

            foreach (var target in new GameObject?[] { null, root, head, guide }) {
                clamp.gameObject.Value = target;
                if (GuideMotion.OnlyExternal(fsm, moves, root) != (target == guide)) {
                    throw new InvalidOperationException("Recheck every guide target, including unresolved bindings.");
                }
            }

            if (GuideMotion.Find([.. states, new("Move", new FsmStateAction())], watching) != null ||
                GuideMotion.Find([new("Idle", new GetFsmBool())], watching) != null) {
                throw new InvalidOperationException("Unknown actions or reads alone cannot identify a guide.");
            }
        }
    }
}

namespace HutongGames.PlayMaker {
    internal sealed class FsmOwnerDefault(GameObject? target) {
        internal GameObject? Value { get; set; } = target;
    }

    internal sealed partial class Fsm {
        public GameObject? GetOwnerDefaultTarget(FsmOwnerDefault target) => target.Value;
    }
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed class CheckAlertRange : FsmStateAction;
    internal sealed class SpawnObjectFromGlobalPool : FsmStateAction;
    internal sealed class GetFsmBool : FsmStateAction;
    internal sealed class SetPosition2D : FsmStateAction {
        public required FsmOwnerDefault GameObject;
    }
    internal sealed class TranslateRandom : FsmStateAction {
        public required FsmOwnerDefault gameObject;
    }
    internal sealed class ClampPosition : FsmStateAction {
        public required FsmOwnerDefault gameObject;
    }
    internal sealed class RandomlyFlipScale : FsmStateAction {
        public required FsmOwnerDefault gameObject;
    }
}
