using System.Collections.Generic;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private const ulong OwnLyingDeadKey = 2;
    internal const int OwnHealthValue = 11;

    internal static bool RestoresCreatureEntry(GameObject creature, CoopSaveUpdate update, bool hasHealth) =>
        update.Values.Count > OwnHealthValue ||
        hasHealth && update.PartCount == OwnToldPart && update.Values.Count == OwnHealthValue && OwnCreatures.Has(creature);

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
        _threadEntries.Clear();
        _unmadeRevivals.Clear();
        ClearCreatureSteps();
        _wordsAsItComesOut.Clear();
    }

    private void ResetCreatureScene() {
        RevealRoomCreatureLooks();
        ResetCreatureReplay();
        _deathsOwed.Clear();
        _diedOfBlows.Clear();
        ForgetSceneCreatures();
    }

    /// <summary>
    /// The creatures that every game runs by itself which died in another player's game, or were dead there as the
    /// local player came in, while they were not out here, with the word of it (see <see cref="UpdateDeathsOwed"/>).
    /// </summary>
    private readonly Dictionary<GameObject, (ClientPlayerData Player, CoopSaveUpdate Word)> _deathsOwed = new();

    private bool KeepDeath(ClientPlayerData player, HealthManager health, CoopSaveUpdate update) {
        var creature = health.gameObject;
        var queued = _deathsOwed.TryGetValue(creature, out var old);
        if (!queued && !health.isDead && creature.activeInHierarchy && !ArenaCoop.WaitsForItsWave(creature) &&
            !CagesLocalPlayer(creature)) return false;
        if (update.PartCount == 2) {
            RememberFatalStrike(player, health, update);
            if (OwnCreatures.HasPlayedDeath(creature, update.Sequence)) return true;
        }
        if (health.isDead && (update.PartCount != 2 || !ComesBackFromDeath(creature))) return true;
        if (queued && ReplacesDeath(old.Word, update)) _deathsOwed.Remove(creature);
        if (_deathsOwed.TryAdd(creature, (player, update))) {
            if (update.PartCount == 2) OwnLosses.WaitForDeath(health, update.Sequence);
            _wordsAsItComesOut.Remove(creature);
            var told = update.PartCount == 1 ? "is dead" : "died";
            Logger.Info(
                $"[Own creatures] '{update.ObjectPath}' {told} in {player.Username}'s game, and " +
                (CagesLocalPlayer(creature)
                    ? "has the local player in its cage here: it dies here if it lets go of them"
                    : "is not out here yet: it dies here as it comes out")
            );
        }
        return true;
    }

    private static bool ReplacesDeath(CoopSaveUpdate old, CoopSaveUpdate next) =>
        old.PartCount == 2 && next.PartCount == 2 &&
        (old.Sequence < next.Sequence || old.Sequence == next.Sequence &&
            old.Key == OwnLyingDeadKey && next.Key != OwnLyingDeadKey);

    private static CoopSaveUpdate? LatestDeath(List<SummonWord> words, CoopSaveUpdate? word = null) {
        foreach (var queued in words) {
            var next = queued.Word;
            if (next.PartCount is 1 or 2 && (word == null || ReplacesDeath(word, next))) word = next;
        }
        return word;
    }

    private void TellUnmadeDeaths(ClientPlayerData player) {
        foreach (var pair in _summonWords) {
            if (LatestDeath(pair.Value) is { } word && OwnCreatures.Find(word.Scene, word.ObjectPath) == null) {
                TellPendingDeath(player, word);
            }
        }
    }

    private CoopSaveUpdate? PendingDeathOf(GameObject creature) {
        CoopSaveUpdate? word = null;
        if (_deathsOwed.TryGetValue(creature, out var pending)) word = pending.Word;
        if (_summonWords.Count != 0 && OwnCreatures.PathOf(creature) is { } at &&
            _summonWords.TryGetValue(at, out var words)) {
            word = LatestDeath(words, word);
        }
        if (word == null || word.PartCount == 2 && OwnCreatures.HasPlayedDeath(creature, word.Sequence)) return null;
        return OwnCreatures.Find(word.Scene, word.ObjectPath) == creature ? word : null;
    }

    private bool TellEntryDeath(ClientPlayerData player, GameObject creature, string scene, string place, bool removed) {
        if (removed) {
            Logger.Info($"[Own creatures] {player.Username} is told that '{place}' is dead here");
            TellTakenAway(player, scene, place);
            return true;
        }
        if (PendingDeathOf(creature) is not { } word || word.Scene != scene || word.ObjectPath != place) return false;
        TellPendingDeath(player, word);
        if (creature.GetComponent<HealthManager>() is { } health) TellRevival(player, word, health);
        return true;
    }

    private void TellRevival(ClientPlayerData player, CoopSaveUpdate death, HealthManager health) {
        if (death.PartCount != 2 || death.Key == 1 || !OwnLosses.HasLaterHealth(health, death.Sequence)) return;
        var (sets, hp) = OwnLosses.SnapshotOf(health);
        Send(new CoopSaveUpdate {
            TargetId = player.Id, Kind = CoopSaveUpdateKind.OwnCreature, Scene = death.Scene, ObjectPath = death.ObjectPath,
            PartCount = OwnSetPart, Sequence = death.Sequence, Key = sets, Amounts = [hp],
            Names = OwnLosses.StepOf(health) is { } step ? [step] : []
        });
    }

    internal static CoopSaveUpdate? EntryHealthOf(HealthManager health) {
        var (sets, hp) = OwnLosses.SnapshotOf(health);
        var pending = OwnLosses.PendingStepOf(health);
        if (health.isDead && (pending == null || !OwnCreatures.IsMarkedDead(health.gameObject)) ||
            !health.gameObject.activeInHierarchy && sets == 0) return null;
        var word = WordOfHealth(health, OwnSetPart, sets, hp);
        word.Sequence = OwnCreatures.DeathsOf(health.gameObject);
        if (pending != null) word.Names = [pending];
        return word;
    }

    /// <summary>
    /// The word of the health of a creature that every game runs by itself (see <see cref="TellOfHealth"/>).
    /// </summary>
    private static CoopSaveUpdate WordOfHealth(HealthManager health, ushort part, ushort sets, int amount) {
        var (scene, path) = OwnCreatures.PathOf(health.gameObject)!.Value;
        return new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.OwnCreature,
            Scene = scene,
            ObjectPath = path,
            PartCount = part,
            Key = sets,
            Amounts = [amount]
        };
    }

    private static string StepName(string fsmName, string stateName) => $"{fsmName}/{stateName}";

    private static void TakeHealthSet(HealthManager health, CoopSaveUpdate update) {
        var step = update.StateName.Length > 0 ? StepName(update.FsmName, update.StateName) : null;
        var sets = (ushort) update.Key;
        string? revival = null;
        if (step == null) {
            var phase = OwnLosses.SnapshotOf(health).Sets;
            if (OwnLosses.IsEarlierLife(health, update.Sequence) || sets < phase) return;
            if (update.Names is [var name]) revival = name;
            else if (sets == phase) revival = OwnLosses.StepOf(health);
        }
        OwnLosses.TakeSet(health, sets, update.Amounts[0], step, revival);
    }

    private void TellPendingDeath(ClientPlayerData player, CoopSaveUpdate word) {
        if (word.PartCount == 1 || word.Key == 1) {
            TellTakenAway(player, word.Scene, word.ObjectPath);
        } else if (word.Values is { Count: >= 4 }) {
            SendLyingDead(player, word.Scene, word.ObjectPath, word.Sequence, word.Values[0], word.Values[1],
                word.Values[2], word.Values[3]);
            if (_unmadeRevivals.TryGetValue((word.Scene, word.ObjectPath), out var waiting)) {
                waiting[player.Id] = (player, player.Movement.EntryOrder);
            }
        }
    }

    private void SendLyingDead(ClientPlayerData player, string scene, string place, ulong number,
        float x, float y, float facing, float rotation) {
        Send(new CoopSaveUpdate {
            TargetId = player.Id,
            Kind = CoopSaveUpdateKind.OwnCreature,
            Scene = scene,
            ObjectPath = place,
            PartCount = 2,
            Sequence = number,
            Key = OwnLyingDeadKey,
            Part = ThrownThings.NoPlayer,
            Values = [x, y, facing, rotation, 0f, 0f]
        });
    }

    private void TellTakenAway(ClientPlayerData player, string scene, string place) {
        Send(new CoopSaveUpdate {
            TargetId = player.Id,
            Kind = CoopSaveUpdateKind.OwnCreature,
            Scene = scene,
            ObjectPath = place,
            PartCount = 1
        });
    }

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
                (!creature.activeInHierarchy || ArenaCoop.WaitsForItsWave(creature) || CagesLocalPlayer(creature) ||
                 creature.GetComponent<HealthManager>() is { isDead: true })) {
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

    /// <summary>
    /// Takes the words that came for a creature that came out here at them, or that its wave or the room had not let
    /// out here yet (see <see cref="ComesOutAsThere"/>), once it is out and its state machines run, or lets go of them
    /// if the room switched it off again.
    /// </summary>
    private void UpdateComingOut() {
        if (_threadEntries.Count != 0) SendThreadEntries();
        if (_wordsAsItComesOut.Count == 0) {
            return;
        }

        var generation = _creatureReplayGeneration;
        using var pending = CreatureReplaySnapshot.Copy(_wordsAsItComesOut);
        foreach (var pair in pending.Items) {
            if (generation != _creatureReplayGeneration) return;
            if (!CreatureReplaySnapshot.IsCurrent(_wordsAsItComesOut, pair)) continue;
            var creature = pair.Key;
            if (creature != null &&
                (ArenaCoop.WaitsForItsWave(creature) || HasNotRun(creature) || IsStarting(creature))) {
                continue;
            }

            _wordsAsItComesOut.Remove(creature!);
            if (creature == null || !creature.activeInHierarchy) {
                Logger.Info("[Own creatures] A creature that came out here at another game's word is gone again");
                continue;
            }

            foreach (var (player, word) in pair.Value) {
                if (generation != _creatureReplayGeneration) return;
                if (creature == null || _deathsOwed.ContainsKey(creature)) break;
                OnOwnCreature(player, word);
            }
        }
    }

    private readonly Dictionary<(GameObject Creature, ushort Id),
        (ClientPlayerData Player, long Order, string Scene, string Place)> _threadEntries = new();

    private void SendCreatureEntry(ClientPlayerData player, GameObject creature, string scene, string place) {
        var nativeHealth = false;
        if (OwnThreads.AwaitingSetup(creature) && !OwnCreatures.IsMarkedDead(creature) &&
            creature.GetComponent<HealthManager>() is { isDead: false } health && PendingDeathOf(creature) == null) {
            nativeHealth = OwnLosses.HasOriginalHealth(health);
            if (!nativeHealth) {
                _threadEntries[(creature, player.Id)] = (player, player.Movement.EntryOrder, scene, place);
                return;
            }
        }
        if (_threadEntries.Count != 0) _threadEntries.Remove((creature, player.Id));
        TellEntryCreature(player, creature, scene, place, nativeHealth);
    }

    private void SendThreadEntries() {
        using var entries = CreatureReplaySnapshot.Copy(_threadEntries);
        foreach (var pair in entries.Items) {
            if (!CreatureReplaySnapshot.IsCurrent(_threadEntries, pair)) continue;
            var (creature, id) = pair.Key;
            var (player, order, scene, place) = pair.Value;
            if (creature == null || !player.IsInLocalScene || player.Movement.EntryOrder != order ||
                !_checkedMembers.Contains(id) || !_playerData.TryGetValue(id, out var current) ||
                !ReferenceEquals(player, current) || IsSceneHost?.Invoke() != true || IsLeavingOnDebugTrip?.Invoke() == true ||
                OwnCreatures.Find(scene, place) != creature) {
                _threadEntries.Remove(pair.Key);
                continue;
            }
            SendCreatureEntry(player, creature, scene, place);
        }
    }
}
