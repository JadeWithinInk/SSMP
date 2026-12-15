using UnityEngine;

namespace SSMP.Game.Client.Save;

internal sealed class BracePose(CoopPose view, tk2dSpriteAnimationClip ground, tk2dSpriteAnimationClip air,
    tk2dSpriteAnimationClip lift) {
    private readonly float _raised = Time.time;
    private float _hit = float.NegativeInfinity;
    private BraceLift? _arc;
    private bool _airborne;

    internal static BracePose? Begin(GameObject actor) {
        if (!actor.TryGetComponent<tk2dSpriteAnimator>(out var animator)) return null;
        var brace = animator.GetClipByName("Parry Stance Ground");
        var lifted = animator.GetClipByName("Parry Stance");
        var up = animator.GetClipByName("UpSlash");
        if (!CoopPose.Usable(brace) || !CoopPose.Usable(up)) return null;
        var pose = CoopPose.Begin(actor, "SSMP Brace");
        return pose != null ? new BracePose(pose, brace, CoopPose.Usable(lifted) ? lifted : brace, up) : null;
    }

    internal void Lift() {
        _hit = Time.time;
        Draw(_airborne);
    }

    internal void Draw(bool airborne) {
        _airborne = airborne;
        var elapsed = Time.time - _hit;
        if (view == null || !BraceTiming.Rising(elapsed, lift.frames.Length, lift.fps)) {
            _arc?.Clear();
            _arc = null;
            if (view == null) return;
            var stance = airborne ? air : ground;
            view.Draw(stance.frames[BraceTiming.Frame(Time.time - _raised, stance.frames.Length, stance.fps)]);
            return;
        }

        var phase = elapsed / BraceTiming.LiftSeconds(lift.frames.Length, lift.fps);
        var index = Mathf.Min((int) (phase * lift.frames.Length), lift.frames.Length - 1);
        view.Draw(lift.frames[index]);
        _arc ??= new BraceLift();
        _arc.Draw(view.transform.position, -Mathf.Sign(view.transform.lossyScale.x), phase);
    }

    internal void End() {
        _arc?.Clear();
        if (view != null) view.End();
    }
}
