using System.Collections.Generic;
using System.Globalization;

namespace SSMP.Game.Client.Save;

/// <summary>
/// A component's name and ordinal among same-named components, including disabled ones in prefab order.
/// </summary>
internal static partial class MachineKeys {
    private static readonly List<PlayMakerFSM> Machines = [];

    public static string Of(PlayMakerFSM machine) {
        machine.GetComponents(Machines);
        try {
            return KeyAt(Machines.IndexOf(machine));
        } finally {
            Machines.Clear();
        }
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
