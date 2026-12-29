using System;
using System.Collections;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client;

internal static class ArenaCatchUpOrder {
    internal enum Entrance { Ordinary, Ring, MessHall, CogRoof, Library }

    internal static bool EntranceFinished(bool ended, BattleSceneStatus? host) =>
        ended || host is BattleSceneStatus.Won or BattleSceneStatus.AlreadyWon;

    internal static bool AtEntranceHeight(float bottom, float top, float floor, float ceiling) =>
        top >= floor && bottom <= ceiling;

    internal static Entrance GetEntrance(string scene) {
        if (scene.Equals("Under_18", StringComparison.OrdinalIgnoreCase)) return Entrance.Ring;
        if (scene.Equals("Bay_Ship_06", StringComparison.OrdinalIgnoreCase)) return Entrance.MessHall;
        if (scene.Equals("Cog_10_Destroyed", StringComparison.OrdinalIgnoreCase)) return Entrance.CogRoof;
        if (scene.Equals("Library_02", StringComparison.OrdinalIgnoreCase)) return Entrance.Library;
        return Entrance.Ordinary;
    }

    internal static bool IsEntranceTrigger(
        Entrance entrance, string owner, string fsm, string state, string message
    ) => (entrance, owner, fsm, state, message) switch {
        (Entrance.CogRoof, "Wake Scene", "Control", "Idle", "ENTER") => true,
        (Entrance.Library, "Door Closer", "Control", "State 1", "ENTER") => true,
        (Entrance.MessHall, "Start Control", "Control", "Idle", "ENTER" or "DID TAUNT" or "NOISE START") => true,
        (Entrance.MessHall, "Start Control", "Control", "Range Check", "START") => true,
        (Entrance.Ring, "Battle Start Sequence", "Start Control", "Idle", "OPEN") => true,
        (Entrance.Ring, "Battle Start Sequence", "Start Control", "Start Pause", "FINISHED") => true,
        _ => false
    };

    public static bool CanCloseLavaRoof(float? heroTop, float roofBottom, bool ended, bool active) =>
        active && !ended && heroTop < roofBottom;

    public static bool IsCompletedOnArrival(BattleSceneStatus status, bool started, bool localSceneHost) =>
        status == BattleSceneStatus.Won && !started && !localSceneHost;

    public static bool IsStaleWave(
        BattleSceneStatus? current, int currentWave, BattleSceneStatus incoming, int incomingWave
    ) => incoming == BattleSceneStatus.Running &&
         (current is BattleSceneStatus.Won or BattleSceneStatus.AlreadyWon ||
          current == BattleSceneStatus.Running && incomingWave < currentWave);

    public static bool StartsNewWave(int current, int incoming) => incoming > current;

    internal static bool ShouldRecheckLastWave<T>(BattleSceneStatus? host, int wave, int current,
        IList waves, HashSet<T> called, Func<T, bool> empty) {
        if (host != BattleSceneStatus.Running || wave < 0 || wave != current || wave != waves.Count - 1 ||
            waves[wave] is not T last || !called.Contains(last)) return false;

        foreach (var entry in waves) {
            if (entry is not T item || !empty(item)) return false;
        }
        return true;
    }
}
