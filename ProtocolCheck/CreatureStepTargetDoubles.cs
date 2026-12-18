namespace HutongGames.PlayMaker {
    internal class FsmStateAction {
        public bool Enabled { get; set; } = true;
        public Fsm? Fsm { get; set; }
    }

    internal sealed class FsmGameObject(string name) {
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
        public FsmState(Fsm fsm) : this("copy") {
            IsInitialized = fsm != null;
        }
        public string Name => name;
        public bool IsInitialized { get; set; } = true;
        public bool ActionsLoaded { get; set; } = true;
        public ActionData ActionData => new(actions);
        public void CopyActionData(FsmState source) => actions = source.ActionData.Serialized;
        public FsmStateAction[] Actions => IsInitialized && ActionsLoaded
            ? actions : throw new InvalidOperationException("Premature PlayMaker action load: " + name);
    }

    internal record ActionData(FsmStateAction[] Serialized) {
        internal List<string> ActionNames => Serialized.Select(a => a.GetType().FullName!).ToList();
    }

    internal sealed partial class Fsm {
        public bool Initialized { get; set; }
        public string Name { get; init; } = "";
        public PlayMakerFSM? FsmComponent { get; init; }
        public UnityEngine.GameObject? GameObject { get; init; }
        public FsmState? PreviousActiveState { get; set; }
        public FsmState? ActiveState { get; set; }
    }
}

namespace HutongGames.PlayMaker.Actions {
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
