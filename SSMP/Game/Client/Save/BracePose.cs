using UnityEngine;

namespace SSMP.Game.Client.Save;

internal sealed class BracePose(CoopPose view, tk2dSpriteAnimationClip brace, tk2dSpriteAnimationClip liftClip) {
    private readonly float _raised = Time.time;
    private float _hit = float.NegativeInfinity;

    internal static BracePose? Begin(GameObject actor) {
        if (!actor.TryGetComponent<tk2dSpriteAnimator>(out var animator)) return null;
        var brace = animator.GetClipByName("Parry Stance Ground");
        var lift = animator.GetClipByName("UpSlash");
        if (!CoopPose.Usable(brace) || !CoopPose.Usable(lift)) return null;
        var view = CoopPose.Begin(actor, "SSMP Brace");
        return view != null ? new BracePose(view, brace, lift) : null;
    }

    internal void Draw(bool lift = false) {
        if (view == null) return;
        if (lift) _hit = Time.time;
        var elapsed = Time.time - _hit;
        var rising = BraceTiming.Rising(elapsed, liftClip.frames.Length, liftClip.fps);
        var clip = rising ? liftClip : brace;
        var index = BraceTiming.Frame(rising ? elapsed : Time.time - _raised, clip.frames.Length, clip.fps);
        view.Draw(clip.frames[index]);
    }

    internal void End() {
        if (view != null) view.End();
    }
}
