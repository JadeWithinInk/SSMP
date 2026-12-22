using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Save;
using Movement = HutongGames.PlayMaker.Actions.WallClingerSetMovementState.MovementStates;

namespace ProtocolCheck {
    internal static class WallClingerRollCheck {
        internal static void Run() {
            var action = new WallClingerSetMovementState();
            var body = new WallClinger();
            foreach (var active in new[] { false, true }) {
                body.IsActive = active;
                action.Target.Body = body;
                foreach (var movement in Enum.GetValues<Movement>()) {
                    action.MovementState.Value = movement;
                    if (WallClingerRoll.StartsRandomMove(action) != (!active && movement == Movement.Active)) {
                        throw new InvalidOperationException($"Unexpected climb roll for {movement}, active={active}.");
                    }
                }
            }

            action.MovementState.Value = Movement.Active;
            action.Target.Body = null;
            if (WallClingerRoll.StartsRandomMove(action)) {
                throw new InvalidOperationException("A missing clinger must not consume a direction roll.");
            }
        }
    }
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed class WallClingerSetMovementState : FsmStateAction {
        internal enum MovementStates { Inactive, Active, MovingUp, MovingDown }
        internal sealed class MovementValue {
            public Enum? Value { get; set; }
        }

        public MovementValue MovementState { get; } = new();
        public ClimbTarget Target { get; } = new();
    }

    internal sealed class ClimbTarget {
        internal WallClinger? Body { get; set; }
        public ClimbTarget GetSafe(FsmStateAction action) => this;

        public bool TryGetComponent<T>(out T result) where T : class {
            result = (Body as T)!;
            return result != null;
        }
    }
}

internal sealed class WallClinger {
    public bool IsActive { get; set; }
}
