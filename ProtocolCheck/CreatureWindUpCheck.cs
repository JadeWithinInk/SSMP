extern alias production;

using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Save;
using CreatureMotion = production::SSMP.Game.Client.Save.CreatureMotion;

namespace ProtocolCheck;

internal static class CreatureWindUpCheck {
    internal static void Run() {
        var clip = new tk2dSpriteAnimationClip {
            wrapMode = tk2dSpriteAnimationClip.WrapMode.LoopSection,
            frames = Enumerable.Range(0, 8).Select(i => new tk2dSpriteAnimationFrame { triggerEvent = i == 5 }).ToArray()
        };
        var animator = new tk2dSpriteAnimator { CurrentClip = clip };
        var play = new Tk2dPlayAnimationWithEvents {
            _sprite = animator, expectedClip = clip, animationTriggerEvent = FsmEvent.Finished
        };
        var state = new FsmState("Charge Antic", play) { Transitions = [new("Charge", "FINISHED")] };
        var pending = new[] { ("Walk", "Roar?"), ("Roar?", "Charge Antic"), ("Charge Antic", "Charge") }
            .Select(pair => (Sender: (ushort) 1, Step: new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.OwnCreature, Scene = "Bay_Island_Clam", ObjectPath = "Clam Goomba (5)",
                FsmName = "Control", PartnerKey = pair.Item1, StateName = pair.Item2
            })).ToList();
        var (warning, exit) = CreatureMotion.ReplayThrough(pending, null, name => name == "Charge");
        Require(warning == pending[1].Step && exit == pending[2].Step, "Charge did not select its warning.");
        for (var frame = 0; frame <= 5; frame++) {
            animator.ClipTimeSeconds = frame / 12f;
            var progress = CoopSave.WindUpProgress(state, exit!.StateName);
            var waits = progress is { } at && CreatureMotion.WaitForWindUp(exit, at.Played, at.Length, 10 + at.Played);
            Require(waits == (frame < 5), $"Charge Antic frame {frame}: expected native trigger at 5/12s, got {progress}.");
        }
        animator.ClipTimeSeconds = .15f;
        Require(CoopSave.WindUpProgress(state, "Retreat") == null, "A different exit should interrupt the attack.");
        play.Enabled = false;
        Require(CoopSave.WindUpProgress(state, "Charge") == null, "A disabled action blocked an attack.");
        play.Enabled = true;
        play.Finished = true;
        Require(CoopSave.WindUpProgress(state, "Charge") == null, "A completed action held the next move.");
        play.Finished = false;
        animator.CurrentClip = new tk2dSpriteAnimationClip { frames = clip.frames };
        Require(CoopSave.WindUpProgress(state, "Charge") == null, "An unrelated replacement clip supplied a trigger.");
        animator.CurrentClip = clip;
        foreach (var fps in new[] { 0f, -1f, float.NaN, float.PositiveInfinity }) {
            animator.ClipFps = fps;
            Require(CoopSave.WindUpProgress(state, "Charge") == null, "An invalid play rate held the move.");
        }
        animator.ClipFps = 12;
        clip.wrapMode = tk2dSpriteAnimationClip.WrapMode.Once;
        clip.frames[5].triggerEvent = false;
        Require(CoopSave.WindUpProgress(state, "Charge") == null, "A clip with no trigger blocked the next step.");
        clip.frames[4].triggerEvent = true;
        var poke = new Tk2dPlayAnimationWithEventsV2 {
            _sprite = animator, expectedClip = clip, animationTriggerEvent = FsmEvent.Finished
        };
        var needle = new FsmState("Poke Antic", poke) { Transitions = [new("Poke", "FINISHED")] };
        Require(CoopSave.WindUpProgress(needle, "Poke") == (.15f, 4 / 12f), "Poke lost its frame-four warning.");
        animator.ClipFps = 24;
        clip.frames = Enumerable.Range(0, 17).Select(i => new tk2dSpriteAnimationFrame {
            triggerEvent = i is 8 or 9 or 12, eventInfo = i == 9 ? "Second" : ""
        }).ToArray();
        var uppercut = new FsmState("Uppercut Antic", play) { Transitions = [new("Uppercut 1", "FINISHED")] };
        Require(CoopSave.WindUpProgress(uppercut, "Uppercut 1") == (.15f, 8 / 24f),
            "The first attack waited for a later strike or the whole clip.");
        var watch = new Tk2dWatchAnimationEventsV2 {
            _sprite = animator, animationTriggerEvent = new("HIT"), eventInfo = new("Second")
        };
        var filtered = new FsmState("Attack Antic", watch) { Transitions = [new("Strike", "HIT")] };
        Require(CoopSave.WindUpProgress(filtered, "Strike") == (.15f, 9 / 24f), "The watch filter was ignored.");
        watch.eventInfo = new("Other");
        Require(CoopSave.WindUpProgress(filtered, "Strike") == null, "A missing event name held the move.");
        var complete = new Tk2dWatchAnimationEvents { _sprite = animator, animationCompleteEvent = FsmEvent.Finished };
        var wait = new Wait { time = new(.5f), timer = .1f, finishEvent = FsmEvent.Finished };
        var timed = new FsmState("Stomp Antic", complete, wait) { Transitions = [new("Stomp", "FINISHED")] };
        Require(CoopSave.WindUpProgress(timed, "Stomp") == (.1f, .5f), "An explicit timer lost precedence.");
        wait.Finished = true;
        Require(CoopSave.WindUpProgress(timed, "Stomp") == (.15f, 17 / 24f), "Clip completion was lost.");
        clip.wrapMode = tk2dSpriteAnimationClip.WrapMode.LoopSection;
        Require(CoopSave.WindUpProgress(timed, "Stomp") == null, "A looping clip may not promise completion.");
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
