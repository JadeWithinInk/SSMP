using System.Collections.Generic;
using UnityEngine;

namespace SSMP.Game.Client.Entity;

internal static partial class OwnCreatures {
    /// <summary>
    /// The creatures whose death this game has told or taken, the boss whose death the game leaves to its state
    /// machines among them, which takes no blow as its last and dies more than once.
    /// </summary>
    private static readonly HashSet<GameObject> Dead = [];

    /// <summary>
    /// How many deaths of each creature this game played, its own and those that it was told, which numbers the word
    /// of each death (see <see cref="CountDeath"/>).
    /// </summary>
    private static readonly Dictionary<GameObject, ulong> Deaths = new();

    /// <summary>
    /// Notes the death of a creature that every game runs by itself, which this game tells or takes once, returning
    /// whether it is the first.
    /// </summary>
    public static bool MarkDead(GameObject creature) {
        return Dead.Add(creature);
    }

    /// <summary>
    /// Whether the death of a creature that every game runs by itself was told or taken (see <see cref="MarkDead"/>).
    /// </summary>
    public static bool IsMarkedDead(GameObject creature) {
        return Dead.Count > 0 && Dead.Contains(creature);
    }

    /// <summary>
    /// Notes that a creature that every game runs by itself that died has health again, as its state machines play a
    /// death that it comes back from, like the bell creature that sinks into the ground and comes up again, whose next
    /// death here is told once more (see <see cref="MarkDead"/>; a word of another game's goes by its number, see
    /// <see cref="TakeDeath"/>). A look of its death that never came goes with it: a flyer that a boss calls out, whose
    /// death looks at no player, would have turned for its next swoop to where the one who killed it had stood (see
    /// <see cref="SeeTargetAtDeath"/>).
    /// </summary>
    public static void MarkAlive(GameObject creature) {
        Dead.Remove(creature);
        ForgetDeathLook(creature);
    }

    /// <summary>
    /// Counts a death of a creature that every game runs by itself that this game tells, returning its number, by
    /// which every other game knows whether it played that death already (see <see cref="TakeDeath"/>).
    /// </summary>
    public static ulong CountDeath(GameObject creature) {
        Deaths.TryGetValue(creature, out var deaths);
        Deaths[creature] = ++deaths;
        return deaths;
    }

    /// <summary>
    /// Takes a death of a creature that every game runs by itself that another game told, by its number there,
    /// returning whether this game has yet to play it: not one that it played already, as its own or at the word of
    /// a third game, which comes again or late. A creature that comes back from its death has health again before such
    /// a word, like the map seller, whose health is set high as her defeat starts, and its death was played once more
    /// (review of cfaf69f; the user's log of 11-21, 21:41:49).
    /// </summary>
    public static bool TakeDeath(GameObject creature, ulong number) {
        if (HasPlayedDeath(creature, number)) {
            return false;
        }

        Deaths[creature] = number;
        Dead.Add(creature);
        return true;
    }

    internal static bool HasPlayedDeath(GameObject creature, ulong number) =>
        Deaths.TryGetValue(creature, out var deaths) && deaths >= number;

    /// <summary>
    /// How many deaths of a creature that every game runs by itself this game played, which a member who comes into
    /// the room counts from (see <see cref="SetDeaths"/>).
    /// </summary>
    public static ulong DeathsOf(GameObject creature) {
        return Deaths.TryGetValue(creature, out var deaths) ? deaths : 0;
    }

    /// <summary>
    /// Has this game count the deaths of a creature that every game runs by itself from as many as the scene host's
    /// game played before the local player came in.
    /// </summary>
    public static void SetDeaths(GameObject creature, ulong deaths) {
        if (deaths > DeathsOf(creature)) Deaths[creature] = deaths;
    }
}
