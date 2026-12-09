using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SSMP.Game.Client.Save;

/// <summary>
/// A component's name and ordinal among same-named components, including disabled ones in prefab order.
/// </summary>
internal static class MachineKeys {
    private static readonly List<PlayMakerFSM> Machines = [];

    public static string Of(PlayMakerFSM machine) {
        machine.GetComponents(Machines);
        try {
            return KeyAt(Machines.IndexOf(machine));
        } finally {
            Machines.Clear();
        }
    }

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

    private static PlayMakerFSM? FirstNamed(string name) {
        foreach (var machine in Machines) {
            if (machine != null && machine.FsmName == name) {
                return machine;
            }
        }

        return null;
    }

    private static string KeyAt(int index) {
        var name = Machines[index].FsmName;
        var ordinal = 1;
        for (var i = 0; i < index; i++) {
            if (Machines[i] != null && Machines[i].FsmName == name) {
                ordinal++;
            }
        }

        if (ordinal == 1) {
            return name;
        }

        var prefix = name + "#";
        var suffix = ordinal.ToString(CultureInfo.InvariantCulture);
        var key = prefix + suffix;
        // Preserve literal names such as "Control#2" alongside the second "Control".
        while (FirstNamed(key) != null) {
            suffix = "0" + suffix;
            key = prefix + suffix;
        }

        return key;
    }
}
