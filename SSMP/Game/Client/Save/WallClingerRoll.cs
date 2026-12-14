using HutongGames.PlayMaker.Actions;

namespace SSMP.Game.Client.Save;

internal static class WallClingerRoll {
    internal static bool StartsRandomMove(WallClingerSetMovementState action) {
        if (action.MovementState?.Value is not WallClingerSetMovementState.MovementStates.Active) {
            return false;
        }

        // Activating a stopped clinger calls StartMovingDirection(0), which rolls the vertical direction.
        var target = action.Target.GetSafe(action);
        return target != null && target.TryGetComponent<WallClinger>(out var clinger) && !clinger.IsActive;
    }
}
