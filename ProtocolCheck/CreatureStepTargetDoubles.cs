using HutongGames.PlayMaker;

namespace HutongGames.PlayMaker {
    internal class FsmStateAction {
        public bool Enabled { get; set; } = true;
        public bool Finished { get; set; }
        public void Finish() => Finished = true;
        public Fsm? Fsm { get; set; }
        public FsmState State { get; set; } = null!;
    }

    internal sealed record FsmFloat(string Name, bool UseVariable = true) {
        public float Value { get; set; }
        public bool IsNone => UseVariable && Name.Length == 0;
    }

    internal sealed class FsmGameObject(string name) {
        public UnityEngine.GameObject? Value { get; set; }
        public bool UseVariable => true;
        public string Name => name;
    }

    internal enum VariableType { GameObject }

    internal sealed class FsmVar(string name) {
        public VariableType Type => VariableType.GameObject;
        public bool useVariable = true;
        public string variableName = name;
    }

    internal sealed class FsmState(string name, params FsmStateAction[] actions) {
        internal float RealStartTime { get; set; }
        public FsmState(Fsm fsm) : this("copy") {
            IsInitialized = fsm != null;
        }
        public string Name => name;
        public Fsm? Fsm { get; init; }
        public FsmTransition[] Transitions { get; init; } = [];
        public bool IsInitialized { get; set; } = true;
        public bool IsSequence { get; set; }
        public bool ActionsLoaded { get; set; } = true;
        public bool HandlesOnEvent { get; set; }
        public ActionData ActionData => new(actions);
        public void CopyActionData(FsmState source) => actions = source.ActionData.Serialized;
        public FsmStateAction[] Actions => IsInitialized && ActionsLoaded
            ? actions : throw new InvalidOperationException("Premature PlayMaker action load: " + name);
    }

    internal record ActionData(FsmStateAction[] Serialized) {
        internal List<string> ActionNames => Serialized.Select(a => a.GetType().FullName!).ToList();
    }

    internal record FsmTransition(string ToState, string EventName) {
        public FsmEvent FsmEvent { get; } = new(EventName);
        public FsmState? ToFsmState { get; init; }
    }

    internal sealed partial class Fsm {
        public bool Initialized { get; set; }
        public string Name { get; init; } = "";
        public PlayMakerFSM? FsmComponent { get; init; }
        public UnityEngine.GameObject GameObject { get; init; } = null!;
        public FsmState? PreviousActiveState { get; set; }
        public FsmState? ActiveState { get; set; }
        public string ActiveStateName => ActiveState?.Name ?? "";
        public Fsm? Host { get; init; }
        public bool IsSwitchingState { get; set; }
        public bool Finished { get; set; }
        public bool Active => !Finished && ActiveState != null;
        internal Action<string>? Reenter { get; set; }
        internal void SetStateAsItRuns(string state) => Reenter!(state);
        public FsmTransition? LastTransition { get; set; }
        public FsmTransition[] GlobalTransitions { get; set; } = [];
    }
}

internal sealed class TimeLimitSet(FsmFloat limit, FsmFloat delay) : FsmStateAction {
    public FsmFloat storeValue = limit, timeDelay = delay;
}

internal sealed class TimeLimitSetV2(FsmFloat limit, FsmFloat delay) : FsmStateAction {
    public FsmFloat StoreValue = limit, TimeDelay = delay;
    public FsmBool CanSet = new("In Alert Range");
    public bool EveryFrame;
}

internal sealed class TimeLimitSetRandom(FsmFloat limit, FsmFloat min, FsmFloat max) : FsmStateAction {
    public FsmFloat StoreValue = limit, MinDelay = min, MaxDelay = max;
    public void OnEnter() { }
}

internal sealed class TimeLimitCheck(FsmFloat limit) : FsmStateAction {
    public FsmFloat storedValue = limit;
    public bool EveryFrame;
}

internal sealed class TimeLimitCheckV2(FsmFloat limit) : FsmStateAction {
    public FsmFloat StoredValue = limit;
    public FsmBool StoreBool = new("Can Attack");
    public bool EveryFrame;
}

internal sealed class TimeLimitRandomBool : FsmStateAction {
    public FsmBool StoreValue = new("Random Bool");
}

internal sealed class OtherTimer(FsmFloat limit) : FsmStateAction {
    public FsmFloat StoreValue = limit;
}

namespace HutongGames.PlayMaker.Actions {
    internal sealed class AutoEquipTool : FsmStateAction { public void OnEnter() { } }
    internal sealed class SpawnPowerUpGetMsg : FsmStateAction { public void OnEnter() { } }
    internal sealed class SpawnSkillGetMsg : FsmStateAction { public void OnEnter() { } }
    internal record Text(string Value);
    internal abstract class WriteVariable(string target, string variable) : FsmStateAction {
        public Text fsmName = new(target);
        public Text variableName = new(variable);
    }
    internal sealed class SetFsmBool(string target, string variable) : WriteVariable(target, variable);
    internal sealed class SetFsmInt(string target, string variable) : WriteVariable(target, variable);
    internal sealed class SetFsmFloat(string target, string variable) : WriteVariable(target, variable);
    internal sealed class FsmIntAdd(string target, string variable) : WriteVariable(target, variable);
    internal sealed class SetGameObject : FsmStateAction {
        public FsmGameObject? variable;
        public FsmGameObject? gameObject;
    }
}
