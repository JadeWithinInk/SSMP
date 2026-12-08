using System;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using PlayMakerMachine = HutongGames.PlayMaker.Fsm;

namespace SSMP.Game.Client.Save;

internal static class LastJudgeBackHop {
    internal const string Antic = "Evade Antic";
    internal const string CoopAntic = "Evade Coop Antic";
    internal const string CoopHop = "Evade Coop";
    internal const float WindUpSeconds = 0.3f;

    private const string Hop = "Evade";
    private const float HopSeconds = 0.25f;

    internal static bool IsControl(PlayMakerMachine fsm) => fsm.Name == "Control" &&
        fsm.GameObject is { } boss && boss != null && boss.name == "Last Judge" &&
        boss.scene.name == "Coral_Judge_Arena";

    internal static FsmState? TryPrepare(PlayMakerMachine fsm, GameObject? target) {
        var players = PlayerTargetRegistry.GetTrackedPlayers();
        if (players.Count != 2 || target == null || !players.Contains(target) || fsm.GetState(Hop) is not { } hop) {
            return null;
        }

        var face = Array.Find(hop.Actions, action => action is FaceObjectV2) as FaceObjectV2;
        var velocity = Array.Find(hop.Actions, action => action is SetVelocityByScale) as SetVelocityByScale;
        var boss = fsm.GameObject;
        if (face == null || velocity == null || !boss.TryGetComponent<Collider2D>(out var body)) {
            return null;
        }

        var offset = target.transform.position.x - boss.transform.position.x;
        var scale = boss.transform.localScale;
        var targetSide = offset > 0f ? 1f : -1f;
        var facing = face.spriteFacesRight.Value ? targetSide : -targetSide;
        var travel = new Vector3(facing * velocity.speed.Value * HopSeconds, 0f);
        var other = players[0] == target ? players[1] : players[0];
        if (travel.x == 0f || (other.transform.position.x - boss.transform.position.x) * travel.x <= 0f) {
            return null;
        }

        var hopBody = HopBody(boss, body, facing);
        var sweep = hopBody;
        sweep.Encapsulate(hopBody.min + travel);
        sweep.Encapsulate(hopBody.max + travel);
        if (!Array.Exists(PlayerTargetRegistry.GetPlayerColliders(other),
                collider => collider != null && collider.enabled && Overlaps(sweep, collider.bounds)) ||
            EnsureStates(fsm) is not { } antic) {
            return null;
        }

        scale.x = Mathf.Abs(scale.x) * facing;
        boss.transform.localScale = scale;
        return antic;
    }

    private static bool Overlaps(UnityEngine.Bounds first, UnityEngine.Bounds second) =>
        first.min.x <= second.max.x && first.max.x >= second.min.x &&
        first.min.y <= second.max.y && first.max.y >= second.min.y;

    private static UnityEngine.Bounds HopBody(GameObject boss, Collider2D collider, float facing) {
        if (!boss.TryGetComponent<tk2dSpriteAnimator>(out var animator) ||
            animator.GetClipByName(Hop) is not { frames.Length: > 0 } clip) {
            return collider.bounds;
        }

        var frame = clip.frames[0];
        if (frame.spriteCollection?.spriteDefinitions[frame.spriteId].colliderVertices is not { Length: 2 } box) {
            return collider.bounds;
        }

        var offset = box[0];
        var transform = boss.transform;
        offset.x *= facing * Mathf.Sign(transform.localScale.x);
        var extent = transform.TransformVector(box[1]);
        var size = 2f * new Vector3(Mathf.Abs(extent.x), Mathf.Abs(extent.y), 0f);
        return new UnityEngine.Bounds(transform.TransformPoint(offset), size);
    }

    internal static FsmState? EnsureStates(PlayMakerMachine fsm) {
        if (fsm.GetState(CoopAntic) is { } installed) {
            return installed;
        }

        if (fsm.GetState(Antic) is not { } antic || fsm.GetState(Hop) is not { } hop) {
            return null;
        }

        var coopAntic = new FsmState(antic) { Name = CoopAntic };
        var coopHop = new FsmState(hop) { Name = CoopHop };
        if (Array.Find(coopAntic.Actions, action => action is Tk2dPlayAnimationWithEvents)
                is not Tk2dPlayAnimationWithEvents animation ||
            Array.Find(coopAntic.Transitions, transition => transition.ToState == Hop) is not { } takeoff ||
            Array.Find(coopHop.Actions, action => action is FaceObjectV2) is not { } turn) {
            return null;
        }

        var slow = new SetAnticDuration(animation);
        slow.Init(coopAntic);
        coopAntic.Actions = [.. coopAntic.Actions, slow];
        foreach (var transition in coopAntic.Transitions) {
            transition.ToFsmState = fsm.GetState(transition.ToState);
        }

        foreach (var transition in coopHop.Transitions) {
            transition.ToFsmState = fsm.GetState(transition.ToState);
        }

        takeoff.ToState = CoopHop;
        takeoff.ToFsmState = coopHop;
        turn.Enabled = false;
        fsm.States = [.. fsm.States, coopAntic, coopHop];
        return coopAntic;
    }

    private sealed class SetAnticDuration(Tk2dPlayAnimationWithEvents animation) : FsmStateAction {
        public override void OnEnter() {
            if (animation._sprite is { } animator && animator.CurrentClip is { frames.Length: > 0 } clip &&
                clip.name == Antic) {
                animator.ClipFps = clip.frames.Length / WindUpSeconds;
            }

            Finish();
        }
    }
}
