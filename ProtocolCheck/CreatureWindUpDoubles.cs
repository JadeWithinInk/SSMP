internal sealed class tk2dSpriteAnimator {
    internal tk2dSpriteAnimationClip? CurrentClip { get; set; }
    internal float ClipTimeSeconds { get; set; }
    internal float ClipFps { get; set; } = 12;
}

internal sealed class tk2dSpriteAnimationClip {
    internal enum WrapMode { Once, Loop, LoopSection, RandomFrame }
    internal WrapMode wrapMode { get; set; }
    internal tk2dSpriteAnimationFrame[] frames { get; set; } = [];
}

internal sealed class tk2dSpriteAnimationFrame {
    internal bool triggerEvent { get; set; }
    internal string eventInfo { get; set; } = "";
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed class Wait : FsmStateAction {
        internal bool realTime { get; set; }
        internal float startTime { get; set; }
        internal FsmEvent? finishEvent { get; set; }
        internal float timer { get; set; }
        internal TimerValue time { get; set; } = new(0);
        internal record TimerValue(float Value, bool UseVariable = false, string Name = "");
    }
    internal class WaitRandom : FsmStateAction {
        internal float startTime { get; set; }
        internal FsmEvent? finishEvent { get; set; }
        internal float timer { get; set; }
        internal float time { get; set; }
    }
    internal sealed class RandomWait : FsmStateAction {
        internal float startTime { get; set; }
        internal FsmEvent? finishEvent { get; set; }
        internal float timer { get; set; }
        internal float time { get; set; }
    }
    internal abstract class ClipAction : FsmStateAction {
        internal tk2dSpriteAnimator? _sprite { get; set; }
        internal FsmEvent? animationTriggerEvent { get; set; }
        internal FsmEvent? animationCompleteEvent { get; set; }
        internal tk2dSpriteAnimationClip? expectedClip { get; set; }
    }
    internal sealed class Tk2dPlayAnimationWithEvents : ClipAction;
    internal sealed class Tk2dPlayAnimationWithEventsV2 : ClipAction;
    internal sealed class Tk2dWatchAnimationEvents : ClipAction;
    internal sealed class Tk2dWatchAnimationEventsV2 : ClipAction {
        internal Filter eventInfo { get; set; } = new("");
        internal record Filter(string Value);
    }
}
