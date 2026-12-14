using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal static class AimSpread {
    internal static bool RollsForSelf(FireAtTarget action) {
        if (action.everyFrame || action.spread is not { IsNone: false } spread || spread.Value == 0f ||
            action.target?.Value == null || action.gameObject == null ||
            action.Fsm is not { GameObject: { } owner } fsm || owner == null) {
            return false;
        }

        return fsm.GetOwnerDefaultTarget(action.gameObject) == owner && owner.TryGetComponent<Rigidbody2D>(out _);
    }
}
