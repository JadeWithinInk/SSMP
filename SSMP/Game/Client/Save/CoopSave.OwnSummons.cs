using System;
using System.Collections.Generic;
using System.Linq;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

/// <summary>
/// The summons of the creatures that every game runs by itself: the creatures of a kind that every game runs by itself
/// that one of them makes as it runs, which every game makes by itself as its own creature does, under the name that
/// the action that made it gives it, the same in every game (see OwnCreatures.MakesSummon), and runs as its own,
/// rolling under that name and taking the steps that go by where the players are from the scene host's game (USER
/// 11-25 "各生各的，不看人的部分投骰子，看人的部分听房主").
///
/// A game a moment behind the scene host's makes a summon a moment later: the words of the scene host's game of it
/// that come before wait for it to be made here and to start, and are taken then, as they came (see
/// <see cref="KeepsSummonWord"/>). A member who comes in after a summon was made is told by the scene host's game what
/// made it, and makes it as that action does, before they are told what any creature does (see
/// <see cref="TakeOwnMade"/>); one that their own creature makes as it starts, which the scene host's made as it
/// started too, is the same one, and so is one that the same action of it makes on its way into a step of the scene
/// host's (see OwnCreatures.MakesSummon). One that is gone here is taken away there, and one that lies dead here, of a
/// death that it comes back from, dies there too (see SendOwnCreaturesTo). With three or four players, every game
/// makes each summon, and every game that comes in later is told of it.
/// </summary>
internal partial class CoopSave {
    /// <summary>
    /// What an update of a creature that every game runs by itself is when the scene host's game tells a member who has
    /// come into the room what made a summon of one there (see <see cref="TellOwnMade"/>): the place of its maker, the
    /// state machine and the state of the action that made it in <see cref="CoopSaveUpdate.Names"/>, and the number of
    /// the action in the state in <see cref="CoopSaveUpdate.Key"/>.
    /// </summary>
    private const ushort OwnMadePart = 18;

    private sealed record SummonWord(ClientPlayerData Player, CoopSaveUpdate Word) {
        public List<Action<HealthManager>>? Losses;
    }

    private readonly Dictionary<(string Scene, string Place), List<SummonWord>> _summonWords = new();
    private readonly Dictionary<(string Scene, string Place),
        Dictionary<ushort, (ClientPlayerData Player, long EntryOrder)>> _unmadeRevivals = new();

    /// <summary>
    /// Keeps a word of the scene host's game of a summon, or of a part of one, that is not made here yet, as its maker
    /// here is a moment behind, or whose state machine has not started yet, which would start over what the word set
    /// it to, or that comes after others that wait, until it is made and started here (see
    /// <see cref="UpdateSummonWords"/>). The word of what made one, for the local player who came in after it was
    /// made, is taken at once (see <see cref="TakeOwnMade"/>). Whether it takes the word.
    /// </summary>
    private bool KeepsSummonWord(ClientPlayerData player, CoopSaveUpdate update) {
        if (update.PartCount == OwnMadePart) {
            TakeOwnMade(update);
            return true;
        }

        var place = update.ObjectPath;
        var key = (update.Scene, place);
        if (!_summonWords.TryGetValue(key, out var words)) {
            if (CanTakeSummonWord(update)) {
                return false;
            }

            words = [];
            _summonWords[key] = words;
            Logger.Info(
                $"[Own creatures] {player.Username}'s game told of '{place}', a summon that is not made or not " +
                "started here yet, and the word waits for it"
            );
        }

        words.Add(new SummonWord(player, update));
        return true;
    }

    private bool HasQueuedFatalStrike(ClientPlayerData sender, uint strike, (string Scene, string Path) at) {
        if (!_summonWords.TryGetValue(at, out var words)) return false;
        foreach (var pending in words) {
            if (ReferenceEquals(pending.Player, sender) && pending.Word.PartCount == 2 &&
                FatalStrike(pending.Word) == strike) return true;
        }
        return false;
    }

    internal bool KeepsSummonLoss(string scene, string place, int amount, ushort sets, bool extra = false) {
        if (amount == 0 || _summonWords.Count == 0) return false;
        var separator = place.IndexOf(OwnCreatures.SummonPartStart);
        if (!extra && separator >= 0 && OwnCreatures.FindPath(scene, place) == null) {
            return KeepUnresolvedPart(scene, place, place[..separator], amount, sets);
        }
        if (AfterSnapshot(scene, place) is not { } tail) return false;
        (tail.Losses ??= []).Add(health => OwnLosses.TakeOff(health, amount, sets));
        return true;
    }

    private bool KeepUnresolvedPart(string scene, string path, string root, int amount, ushort sets) {
        var anchors = new Dictionary<string, SummonWord>();
        foreach (var key in _summonWords.Keys) {
            if (key.Scene == scene && (key.Place == root || key.Place.StartsWith(root + OwnCreatures.SummonPartStart,
                    StringComparison.Ordinal)) && AfterSnapshot(scene, key.Place) is { } tail) {
                anchors[key.Place] = tail;
            }
        }
        if (anchors.Count == 0) return false;

        OwnLosses.OweToSummon(scene, path, amount, sets, false, health => {
            if (OwnCreatures.PathOf(health.gameObject) is { } at && at.Scene == scene &&
                anchors.TryGetValue(at.Path, out var tail) && _summonWords.TryGetValue(at, out var words) &&
                words.Contains(tail)) {
                (tail.Losses ??= []).Add(target => OwnLosses.TakeOff(target, amount, sets));
            } else {
                OwnLosses.TakeOff(health, amount, sets);
            }
        });
        return true;
    }

    internal bool KeepsSummonHit(HealthManager struck, bool extra, Action replay) {
        if (_summonWords.Count == 0) return false;
        var health = OwnLosses.DamageTarget(struck, extra);
        if (OwnCreatures.PathOf(health.gameObject) is not { } at ||
            AfterSnapshot(at.Scene, at.Path) is not { } tail) return false;
        (tail.Losses ??= []).Add(target => {
            if (target == health && struck != null) replay();
        });
        return true;
    }

    private SummonWord? AfterSnapshot(string scene, string place) =>
        _summonWords.TryGetValue((scene, place), out var words) &&
        words.Exists(item => item.Losses != null || IsSummonSnapshot(item.Word))
            ? words[^1] : null;

    private static bool IsSummonSnapshot(CoopSaveUpdate update) =>
        update.PartCount == OwnSetPart && update.FsmName.Length == 0 && update.StateName.Length == 0;

    private static readonly List<PlayMakerFSM> SummonMachines = [];

    private static bool HasRunningMachine(GameObject thing, bool allowMissing) {
        var first = thing.GetComponent<PlayMakerFSM>();
        if (first == null) return allowMissing;
        if (first.Fsm?.ActiveState != null) return true;
        if (first.isActiveAndEnabled || !thing.activeInHierarchy) return false;
        thing.GetComponents(SummonMachines);
        var running = SummonMachines.Exists(static machine =>
            machine != null && machine.isActiveAndEnabled && machine.Fsm?.ActiveState != null);
        SummonMachines.Clear();
        return running;
    }

    private static bool CanTakeSummonWord(CoopSaveUpdate update) {
        if (IsSummonSnapshot(update)) {
            var target = OwnCreatures.FindPath(update.Scene, update.ObjectPath);
            return target != null && (target.GetComponent<HealthManager>() != null ||
                HasRunningMachine(target, allowMissing: false));
        }

        if (OwnCreatures.Find(update.Scene, update.ObjectPath) is not { } thing) {
            return false;
        }

        if (update.PartCount == OwnThreads.WordPart && update.Amounts is [OwnThreads.SetupWord, _, _]) return true;
        if (update.FsmName.Length == 0) return HasRunningMachine(thing, allowMissing: true);
        var machine = MachineKeys.FindOn(thing, update.FsmName);
        return machine == null || machine.Fsm?.ActiveState != null;
    }

    private void InheritSummonHealth() {
        var generation = _creatureReplayGeneration;
        foreach (var key in _summonWords.Keys.ToList()) {
            if (generation != _creatureReplayGeneration) return;
            if (!_summonWords.TryGetValue(key, out var words)) continue;
            if (OwnCreatures.FindPath(key.Scene, key.Place)?.GetComponent<HealthManager>() is { } health) {
                InheritSummonHealth(key, words, health, generation);
            } else if (LatestDeath(words) is { PartCount: 2, Key: not 1 } &&
                       words.Exists(item => item.Word.PartCount == OwnSetPart)) {
                _unmadeRevivals[key] = new();
            }
        }
    }

    private void InheritSummonHealth((string Scene, string Place) key, List<SummonWord> words,
        HealthManager health, ulong generation) {
        var remaining = words.Where(item => !IsHealth(item))
            .Select(item => item.Losses == null ? item : item with { Losses = null }).ToList();
        if (remaining.Count == 0) _summonWords.Remove(key);
        else _summonWords[key] = remaining;
        foreach (var item in words) {
            if (generation != _creatureReplayGeneration || health == null) break;
            if (item.Word.PartCount == 2 && !OwnCreatures.HasPlayedDeath(health.gameObject, item.Word.Sequence)) {
                OwnLosses.WaitForDeath(health, item.Word.Sequence);
            }
            if (IsHealth(item)) TakeWordOfHealth(item.Player, item.Word);
            ApplySummonLosses(item, health, generation);
        }

        static bool IsHealth(SummonWord item) => item.Word.PartCount is OwnLossPart or OwnSetPart or OwnHealPart;
    }

    private void ApplySummonLosses(SummonWord word, HealthManager health, ulong generation) {
        if (word.Losses is not { } losses) return;
        word.Losses = null;
        foreach (var apply in losses) {
            if (generation != _creatureReplayGeneration || health == null) break;
            apply(health);
        }
    }

    /// <summary>
    /// Takes the words of the scene host's game that waited for summons, as they came, of each that is made and has
    /// started here (see <see cref="KeepsSummonWord"/>).
    /// </summary>
    private void UpdateSummonWords() {
        if (_summonWords.Count == 0) {
            return;
        }

        var generation = _creatureReplayGeneration;
        foreach (var key in _summonWords.Keys.ToList()) {
            if (generation != _creatureReplayGeneration) return;
            if (!_summonWords.TryGetValue(key, out var words)) continue;
            if (_unmadeRevivals.ContainsKey(key) &&
                OwnCreatures.FindPath(key.Scene, key.Place)?.GetComponent<HealthManager>() is { } body &&
                _unmadeRevivals.Remove(key, out var recipients) && IsSceneHost?.Invoke() == true) {
                InheritSummonHealth(key, words, body, generation);
                if (generation != _creatureReplayGeneration) return;
                if (!_summonWords.TryGetValue(key, out words)) continue;
                if (body != null && PendingDeathOf(body.gameObject) is { } death &&
                    IsLeavingOnDebugTrip?.Invoke() != true && IsSceneHost?.Invoke() == true) {
                    foreach (var (member, order) in recipients.Values) {
                        if (member.IsInLocalScene && member.Movement.EntryOrder == order && _checkedMembers.Contains(member.Id) &&
                            _playerData.TryGetValue(member.Id, out var current) && ReferenceEquals(current, member)) {
                            TellRevival(member, death, body);
                        }
                    }
                }
            }
            if (!CanTakeSummonWord(words[0].Word)) continue;

            _summonWords.Remove(key);
            Logger.Info(
                $"[Own creatures] '{key.Place}' is ready to resume {words.Count} queued word(s)"
            );
            foreach (var pending in words) {
                if (generation != _creatureReplayGeneration) return;
                OnOwnCreature(pending.Player, pending.Word);
                if (generation != _creatureReplayGeneration) return;
                if (pending.Losses == null) {
                    continue;
                }

                if (_summonWords.TryGetValue(key, out var waiting) && waiting[^1].Word == pending.Word) {
                    waiting[^1].Losses = pending.Losses;
                } else if (OwnCreatures.FindPath(key.Scene, key.Place)?.GetComponent<HealthManager>() is { } health) {
                    ApplySummonLosses(pending, health, generation);
                }
            }
        }
    }

    /// <summary>
    /// Tells a member who has come into the room what made a summon here, or a creature that a part of the room made
    /// (see <see cref="TakeOwnMade"/>), before what it does.
    /// </summary>
    /// <param name="player">The member.</param>
    /// <param name="scene">The scene of the creature.</param>
    /// <param name="place">Its place.</param>
    /// <param name="maker">What made it.</param>
    private void TellOwnMade(ClientPlayerData player, string scene, string place, OwnCreatures.SummonMaker maker) {
        Logger.Info(
            $"[Own creatures] {player.Username} is told that '{maker.Place}' made '{place}' here in '{maker.State}' " +
            $"of '{maker.Fsm}'"
        );
        Send(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.OwnCreature,
            TargetId = player.Id,
            Scene = scene,
            ObjectPath = place,
            PartCount = OwnMadePart,
            Names = [maker.Place, maker.Fsm, maker.State, maker.Under],
            Key = (ulong) maker.Action
        });
    }

    /// <summary>
    /// Makes a summon that the scene host's game made before the local player came in, or a creature that a part of
    /// the room made there, as the action that made it there makes it (see OwnCreatures.MakeSummonAsTold), whose state
    /// comes next. One that is here already, as its maker here made it as it started, as it did there, is that one.
    /// </summary>
    private static void TakeOwnMade(CoopSaveUpdate update) {
        var place = update.ObjectPath;
        var maker = new OwnCreatures.SummonMaker(
            update.Names[0], update.Names[1], update.Names[2], (int) update.Key, update.Names[3]
        );
        var told = $"'{maker.Place}' made '{place}' in '{maker.State}' of '{maker.Fsm}' in the scene host's game";
        if (OwnCreatures.Find(update.Scene, place) != null) {
            Logger.Info($"[Own creatures] {told}, which is here already");
            return;
        }

        Logger.Info(
            OwnCreatures.MakeSummonAsTold(place, maker) != null
                ? $"[Own creatures] {told}, and makes it here too"
                : $"[Own creatures] {told}, whose maker or action is not here"
        );
    }
}
