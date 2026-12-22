using System.Collections.Generic;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private ulong _creatureReplayGeneration;

    /// <summary>
    /// The words of other games for each creature that came out here at one of them, or that its wave or the room has
    /// let out there and not here yet (see <see cref="ComesOutAsThere"/>), and for its parts, in the order they came,
    /// taken once it is out and its state machines run.
    /// </summary>
    private readonly Dictionary<GameObject, List<(ClientPlayerData Player, CoopSaveUpdate Word)>> _wordsAsItComesOut =
        new();

    /// <summary>
    /// Lets go of the words for the creatures that are not out here yet, as this game runs the room now, in which they
    /// come out by themselves: the last words of a game that had left long before were played over them (review of
    /// 3ca6e9e).
    /// </summary>
    public void OnBecomeSceneHost() {
        ForgetPartLooks(finishLocally: true);
        ResetCreatureReplay();
        InheritSummonHealth();
        TellEarlyComers();
    }

    private void ResetCreatureReplay() {
        _creatureReplayGeneration++;
        ClearCreatureSteps();
        _wordsAsItComesOut.Clear();
    }

    private void ResetCreatureScene() {
        RevealRoomCreatureLooks();
        ResetCreatureReplay();
        _deathsOwed.Clear();
        ForgetSceneCreatures();
    }

    /// <summary>
    /// The creatures that every game runs by itself which died in another player's game, or were dead there as the
    /// local player came in, while they were not out here, with the word of it (see <see cref="UpdateDeathsOwed"/>).
    /// </summary>
    private readonly Dictionary<GameObject, (ClientPlayerData Player, CoopSaveUpdate Word)> _deathsOwed = new();

    /// <summary>
    /// Has the creatures that died in another player's game while they were not out here die here as they come out,
    /// and those whose cage had the local player as they let go of them, by the word that told of it (see
    /// <see cref="OnOwnCreature"/>).
    /// </summary>
    private void UpdateDeathsOwed() {
        if (_deathsOwed.Count == 0) {
            return;
        }

        var generation = _creatureReplayGeneration;
        using var pending = CreatureReplaySnapshot.Copy(_deathsOwed);
        foreach (var pair in pending.Items) {
            if (generation != _creatureReplayGeneration) {
                return;
            }

            var creature = pair.Key;
            if (creature != null &&
                (!creature.activeInHierarchy || ArenaCoop.WaitsForItsWave(creature) || CagesLocalPlayer(creature))) {
                continue;
            }

            if (!CreatureReplaySnapshot.IsCurrent(_deathsOwed, pair)) {
                continue;
            }

            _deathsOwed.Remove(creature!);
            var (player, word) = pair.Value;
            if (creature != null && OwnCreatures.Find(word.Scene, word.ObjectPath) == creature) {
                OnOwnCreature(player, word);
            }
        }
    }
}
