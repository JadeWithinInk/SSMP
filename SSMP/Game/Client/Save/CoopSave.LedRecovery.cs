using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using SSMP.Game.Client.Entity;
using SSMP.Util;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    private readonly record struct SilkExit(FsmState From, FsmTransition Way, FsmState Into, FsmEventData Source);
    private readonly Dictionary<Fsm, SilkExit> _silkExits = new();

    private void ForgetSilkExit(Fsm fsm) {
        if (_silkExits.Count != 0) _silkExits.Remove(fsm);
    }

    /// <summary>
    /// The state machines of creatures that every game runs by itself here in a move that another player's game leads
    /// (see <see cref="FollowLedMove"/>).
    /// </summary>
    private readonly Dictionary<Fsm, LedMove> _ledMoves = new();

    /// <summary>
    /// The latest move of each player's that the scene host's game met on each state machine of a creature that every
    /// game runs by itself, by its number, whether it took it up or not (see <see cref="MeetLedMove"/>): a step of it,
    /// or of one before it, that comes after goes nowhere.
    /// </summary>
    private readonly Dictionary<(Fsm Fsm, ushort Leader), ulong> _ledMovesMet = new();

    /// <summary>
    /// The steps of moves of other players' that came to the scene host's game before it met the move, in the order
    /// that they came, each taken as the move starts here or let go of where it never does (see
    /// <see cref="MeetLedMove"/>). The steps that the state machine of a creature takes at once as a blow extracts from
    /// it are told before the blow, and come before it, and the blow may be held besides (review of 92d7aab: the
    /// scene host's game let them go, and the fat one stood where it gave way to the blow all through the extraction).
    /// </summary>
    private readonly Dictionary<Fsm, List<(ushort Leader, ulong Number, ulong Step, string Into)>> _earlyLedSteps =
        new();

    /// <summary>
    /// The step of a move that another game leads that the scene host's game takes now, until it is taken (see
    /// <see cref="TakeLedStepHere"/>), or null.
    /// </summary>
    private (Fsm Fsm, string Into)? _ledStep;

    /// <summary>
    /// A move of another player's that a state machine of a creature that every game runs by itself here follows,
    /// which the game of that player leads.
    /// </summary>
    /// <param name="states">The states of the move.</param>
    /// <param name="hero">The variable of the hero of the state machine, which holds that player's character until the
    /// move is over, if it has one.</param>
    /// <param name="leader">The player.</param>
    /// <param name="number">The number that their game gave the move, which its steps carry (see
    /// <see cref="TellLedStep"/>): the number of their blow that set it off, for an extraction, and of the grab, for a
    /// grab (see CoopSave.OwnCatches).</param>
    /// <param name="byHost">Whether this game took it up as the scene host's, which takes its steps from the game that
    /// leads it (see <see cref="TakeLedStep"/>), rather than as a game that follows the scene host's, which takes the
    /// scene host's.</param>
    private sealed class LedMove(
        HashSet<FsmState> states,
        FsmGameObject? hero,
        ushort leader,
        ulong number,
        bool byHost
    ) {
        public readonly HashSet<FsmState> States = states;
        public readonly FsmGameObject? Hero = hero;
        public readonly ushort Leader = leader;
        public readonly ulong Number = number;
        public readonly bool ByHost = byHost;

        /// <summary>
        /// For the scene host's game, the number of the step of the move that it takes next (see
        /// <see cref="TakeLedSteps"/>).
        /// </summary>
        public ulong Next = 1;

        /// <summary>
        /// For the scene host's game, the steps of the move that came before one that comes before them, by their
        /// number: the state that each went to.
        /// </summary>
        public readonly Dictionary<ulong, string> Pending = new();

        /// <summary>
        /// The switch of its own that it was last held at, which the log tells once.
        /// </summary>
        public string? Held;
        public bool SilkLook;
        public SilkExit? Interrupted;
    }

    /// <summary>
    /// Has a state machine of a creature that every game runs by itself here follow a move of another player's, which
    /// the game of that player leads (see <see cref="HoldsInLedMove"/>).
    /// </summary>
    private void FollowLedMove(Fsm fsm, HashSet<FsmState> states, FsmGameObject? hero, ushort leader, ulong number,
        bool silkLook = false) {
        ForgetSilkExit(fsm);
        _ledMoves[fsm] = new LedMove(states, hero, leader, number, IsSceneHost?.Invoke() == true) { SilkLook = silkLook };
    }

    /// <summary>
    /// Whether a state machine in a move that another player's game leads (see <see cref="FollowLedMove"/>) is held at
    /// a switch of its own: only a step that the scene host's game takes from the game that leads (see
    /// <see cref="TakeLedStep"/>), a step of the scene host's in every other game, or the death of the creature takes
    /// it on in the move or out of it, its own here or another game's that it is told, as the game tells its state
    /// machines of it (HealthManager.Die): a death by a blow of the scene host's player as another player extracted
    /// from it would go nowhere there. A game that follows the scene host's went on through the move by itself where
    /// its states took their way by what they do themselves, which ran it ahead of the scene host's, as into the air
    /// with a player whose grab the game that leads it had broken off, and held its way out of the move until the
    /// scene host's step out of it, kept as one that it would get to by itself, was taken a second later (review of
    /// 4aae450): a step of the scene host's in the move is taken as it comes (see OnOwnCreature). Not by a way that
    /// something of this game takes it, like a blow of its own player that extracts from it, which would have this game
    /// lead a move of its own in it. One out of the move ends it here, and the hero of the state machine is this game's
    /// player again.
    /// </summary>
    private bool HoldsInLedMove(Fsm fsm, FsmState toState) {
        if (!_ledMoves.TryGetValue(fsm, out var move) || fsm.ActiveState is not { } at || !move.States.Contains(at)) {
            return HoldsLateFinish(fsm, toState);
        }

        var creature = OwnCreatures.Owning(fsm.GameObject) ?? fsm.GameObject;
        var place = OwnCreatures.PlaceOf(fsm.GameObject);
        var dies = creature.TryGetComponent<HealthManager>(out var health) && (health.isDead || health.hp <= 0);
        var isLedStep = _ledStep is { } step && step.Fsm == fsm && step.Into == toState.Name;
        if (isLedStep) {
            _ledStep = null;
        }

        if (OwnCreatures.PlaysSceneHostsStep(fsm) || isLedStep || dies) {
            move.Held = null;
            move.Interrupted = null;
            if (!move.States.Contains(toState)) {
                StopFollowing(fsm, move);
                var why = isLedStep ? "as the game that leads it tells"
                    : dies ? "as it dies"
                    : "as the scene host's game tells";
                Logger.Info(
                    $"[Own creatures] '{place}' goes out of move {move.Number} of the player {move.Leader}'s from " +
                    $"'{at.Name}' to '{toState.Name}' of '{fsm.Name}', {why}"
                );
            }

            return false;
        }

        if (move.SilkLook && move.Interrupted == null && fsm.IsSwitchingState &&
            ReferenceEquals(MachineSwitchToStateField?.GetValue(fsm), toState) && fsm.LastTransition is { } way &&
            Fsm.EventData?.SentByFsm is { } sender && sender.GameObject == fsm.GameObject &&
            CanContinueSilk(fsm, at, way, toState)) {
            var source = new FsmEventData {
                SentByFsm = sender,
                SentByState = Fsm.EventData.SentByState,
                SentByAction = Fsm.EventData.SentByAction
            };
            move.Interrupted = new SilkExit(at, way, toState, source);
        }
        var held = $"{at.Name}>{toState.Name}";
        if (move.Held != held) {
            move.Held = held;
            Logger.Info(
                $"[Own creatures] '{place}' would go from '{at.Name}' to '{toState.Name}' of '{fsm.Name}' here, in a " +
                $"move of the player {move.Leader}'s, which goes on as the game that leads it tells"
            );
        }

        return true;
    }

    private bool HoldsLateFinish(Fsm fsm, FsmState toState) {
        if (!_silkExits.TryGetValue(fsm, out var exit) || exit.From != fsm.ActiveState ||
            exit.Way.EventName == "FINISHED" || fsm.LastTransition is not { EventName: "FINISHED" } way ||
            !fsm.IsSwitchingState || !ReferenceEquals(MachineSwitchToStateField?.GetValue(fsm), toState) ||
            way.ToFsmState != toState || System.Array.IndexOf(exit.From.Transitions, way) < 0 ||
            Fsm.EventData?.SentByFsm != fsm || OwnCreatures.PlaysSceneHostsStep(fsm)) {
            return false;
        }
        var creature = OwnCreatures.Owning(fsm.GameObject) ?? fsm.GameObject;
        return !creature.TryGetComponent<HealthManager>(out var health) || !health.isDead && health.hp > 0;
    }

    private static bool CanContinueSilk(Fsm fsm, FsmState at, FsmTransition way, FsmState into) {
        if (at.HandlesOnEvent || at == into || way.FsmEvent == null || way.ToFsmState != into ||
            string.IsNullOrEmpty(way.EventName) || !into.IsInitialized || !into.ActionsLoaded) return false;
        foreach (var global in fsm.GlobalTransitions) {
            if (global.EventName == way.EventName) return false;
        }
        foreach (var action in into.Actions) {
            if (action == null || action.Enabled && action.GetType().Name.StartsWith("GetEvent", System.StringComparison.Ordinal)) {
                return false;
            }
        }
        foreach (var local in at.Transitions) {
            if (local.EventName == way.EventName) return ReferenceEquals(local, way);
        }
        return false;
    }

    private void ResumeSilkExits() {
        if (_silkExits.Count == 0 ||
            !SceneAuthority.CanResumeHeldCreatures(_netClient.IsConnected, OwnCreatures.SceneRole?.Invoke())) return;

        var generation = _creatureReplayGeneration;
        using var pending = CreatureReplaySnapshot.Copy(_silkExits);
        foreach (var pair in pending.Items) {
            if (generation != _creatureReplayGeneration) return;
            if (!CreatureReplaySnapshot.IsCurrent(_silkExits, pair)) continue;
            var (fsm, exit) = pair;
            if (fsm.FsmComponent == null || !ReferenceEquals(fsm.FsmComponent.Fsm, fsm) ||
                fsm.ActiveState != exit.From || _ledMoves.ContainsKey(fsm) || fsm.IsSwitchingState) {
                _silkExits.Remove(fsm);
                continue;
            }
            if (!fsm.FsmComponent.isActiveAndEnabled || !fsm.Active) continue;
            _silkExits.Remove(fsm);
            if (!CanContinueSilk(fsm, exit.From, exit.Way, exit.Into)) continue;
            if (exit.Source.SentByFsm is { } source && (source.FsmComponent == null ||
                source.GameObject != fsm.GameObject || !ReferenceEquals(source.FsmComponent.Fsm, source))) continue;
            var creature = OwnCreatures.Owning(fsm.GameObject) ?? fsm.GameObject;
            if (creature.TryGetComponent<HealthManager>(out var health) && (health.isDead || health.hp <= 0)) continue;
            fsm.DoAsItRuns(() => fsm.ProcessEvent(exit.Way.FsmEvent, exit.Source));
        }
    }

    /// <summary>
    /// Has a state machine no longer follow a move of another player's (see <see cref="FollowLedMove"/>): its hero is
    /// this game's player again.
    /// </summary>
    private void StopFollowing(Fsm fsm, LedMove move) {
        _ledMoves.Remove(fsm);
        if (move.Hero != null && HeroController.SilentInstance is { } hero) {
            move.Hero.Value = hero.gameObject;
        }
    }

    /// <summary>
    /// Ends a move of another player's that a state machine of a creature that every game runs by itself follows here,
    /// whose steps no longer come to this game: as their player left the room, or as this game, which followed it as
    /// one that follows the scene host's, is the scene host now (review of 4aae450: the scene host's creature, held at
    /// every switch of its own in the move, waited for good). In the scene host's game, which every other game takes
    /// the steps of, a creature in an extraction is let go of as the game lets go of one when the hero who extracts is
    /// hurt, or else extracted (see CoopSave.ExtractEndOf), and any other move it goes on with by itself, like the
    /// flight and the throw of a grab.
    /// </summary>
    private void EndLedMove(Fsm fsm, LedMove move, string why) {
        StopFollowing(fsm, move);
        var at = fsm.ActiveState;
        var end = SceneAuthority.CanResumeHeldCreatures(_netClient.IsConnected, OwnCreatures.SceneRole?.Invoke()) &&
                  at != null && move.States.Contains(at) &&
                  ExtractStates(fsm) is { } states && states.Contains(at)
            ? ExtractEndOf(states)
            : null;
        Logger.Info(
            $"[Own creatures] '{OwnCreatures.PlaceOf(fsm.GameObject)}' goes out of move {move.Number} of the player " +
            $"{move.Leader}'s in '{fsm.ActiveStateName}' of '{fsm.Name}', {why}" +
            (end != null ? $", into '{end}', an end of the extraction" : "")
        );
        if (end != null) {
            fsm.SetStateAsItRuns(end);
        } else if (move.Interrupted is { } exit && exit.From == at) {
            _silkExits[fsm] = exit;
        }
    }

    /// <summary>
    /// Ends each move of another player's that a state machine here followed as one that follows the scene host's, once
    /// this game is the scene host (see <see cref="EndLedMove"/>): it took the scene host's steps of it, and none of
    /// the game that leads it, whose steps of it come to the new scene host as to one that has not met it.
    /// </summary>
    private void UpdateLedMoves() {
        if (_ledMoves.Count != 0 && IsSceneHost?.Invoke() == true) {
            foreach (var pair in _ledMoves.ToList()) {
                if (!pair.Value.ByHost) {
                    EndLedMove(pair.Key, pair.Value, "as this game is the scene host now");
                }
            }
        }
        ResumeSilkExits();
    }

    /// <summary>
    /// Ends the moves that a player's game leads that state machines here follow, as they left the room or the game
    /// (see <see cref="EndLedMove"/>), and forgets the moves of theirs met here and the steps that wait for one: their
    /// game, started again, numbers its moves anew, whose steps would go nowhere here.
    /// </summary>
    private void ForgetLedMovesOf(ushort id) {
        foreach (var pair in _ledMoves.ToList()) {
            if (pair.Value.Leader == id) {
                EndLedMove(pair.Key, pair.Value, "as their player left the room");
            }
        }

        foreach (var met in _ledMovesMet.Keys.Where(key => key.Leader == id).ToList()) {
            _ledMovesMet.Remove(met);
        }

        foreach (var pair in _earlyLedSteps.ToList()) {
            pair.Value.RemoveAll(step => step.Leader == id);
            if (pair.Value.Count == 0) {
                _earlyLedSteps.Remove(pair.Key);
            }
        }
    }
}
