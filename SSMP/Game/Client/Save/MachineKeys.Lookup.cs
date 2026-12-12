using UnityEngine;

namespace SSMP.Game.Client.Save;

internal static partial class MachineKeys {
    public static string Of(HutongGames.PlayMaker.Fsm fsm) {
        return fsm.FsmComponent is { } machine && machine != null && machine.Fsm == fsm ? Of(machine) : fsm.Name;
    }

    public static PlayMakerFSM? Find(GameObject owner, string key) {
        owner.GetComponents(Machines);
        try {
            if (FirstNamed(key) is { } first) {
                return first;
            }

            var separator = key.LastIndexOf('#');
            if (separator < 0) {
                return null;
            }

            var name = key[..separator];
            for (var i = 0; i < Machines.Count; i++) {
                if (Machines[i] != null && Machines[i].FsmName == name && KeyAt(i) == key) {
                    return Machines[i];
                }
            }

            return null;
        } finally {
            Machines.Clear();
        }
    }

    public static PlayMakerFSM? FindOn(GameObject owner, string key) {
        return Find(owner, key) is { isActiveAndEnabled: true, Fsm: not null } machine ? machine : null;
    }

    internal static HutongGames.PlayMaker.Fsm? SeparateControl(HutongGames.PlayMaker.Fsm fsm) =>
        fsm.Name != "Control" && fsm.GameObject is { } owner && owner != null &&
        FindOn(owner, "Control")?.Fsm is { Initialized: true, ActiveState: not null } control ? control : null;
}
