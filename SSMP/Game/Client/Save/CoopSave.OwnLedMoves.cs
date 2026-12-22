using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

// SSMP.Fsm hides the Fsm type of PlayMaker in this namespace
using Fsm = HutongGames.PlayMaker.Fsm;

/// <summary>
/// The moves of a creature that every game runs by itself that act on one player and go by what that player does and
/// what befalls them, which the game of that player leads: an extraction by them (see CoopSave.OwnExtracts) and a grab
/// of them (see CoopSave.OwnCatches), like the struggle of the player held in a maw, which that player presses, and
/// the chewing that goes on until their health is low, and a move that a state machine that each game runs by itself
/// for its own player sets off and that goes by what that player has, like the swallow of a bomb that they threw,
/// which goes by whether they have the pouch of poison on (see CoopSave.OwnTells). No other game can play such a move
/// by itself.
///
/// The game of that player plays it by itself, as the game does, and in a game that follows the scene host's, that is
/// a move of its own to its end, whose every step, the one out of it too, it tells the scene host's game, with the
/// number that it gave the move and the number of the step in it (see <see cref="TellLedStep"/>). The scene host's
/// game, playing that player's move, takes these steps in their order and no step of its own creature's (see
/// <see cref="TakeLedStep"/>), and every other game takes the steps of the scene host's as they come: nothing of a
/// game's own takes the creature on in a move that another game leads, like a hurt of its own player, a look at its
/// own player's health or the end of a wait, until the word of the game that leads it does, or its death (see
/// <see cref="HoldsInLedMove"/>; USER 11-25 "套现有规则": the caught player's game leads). The scene host's game takes
/// up one move at a time: one of another player's that comes while the creature is in a move already goes nowhere, and
/// its steps neither (see <see cref="MeetLedMove"/>). A move whose player left the room ends in every game, and so
/// does one that a game followed as it followed the scene host's, once it is the scene host (see
/// <see cref="EndLedMove"/>). With three or four players, each move is the game of its own player's, and every other
/// game shows it.
/// </summary>
internal partial class CoopSave {
    /// <summary>
    /// What an update of a creature that every game runs by itself is when it tells a step of a move that the game of
    /// the player it acts on leads (see <see cref="TellLedStep"/>): the state that it went from, the one that it went
    /// to, the number of the move in <see cref="CoopSaveUpdate.Sequence"/> and the number of the step in the move, from
    /// 1, in <see cref="CoopSaveUpdate.Key"/>.
    /// </summary>
    private const ushort OwnLedStepPart = 17;

    /// <summary>
    /// The player whose move a state machine of a creature that every game runs by itself is in here, as a throw names
    /// them (see ThrownThings.CodeOf): of another player's, which their game leads, or of this game's player, like an
    /// extraction by them, or no one's.
    /// </summary>
    private ushort LeaderCodeOf(Fsm fsm) {
        return _ledMoves.TryGetValue(fsm, out var move) ? move.Leader
            : ExtractStates(fsm) is { } states && fsm.ActiveState is { } at && states.Contains(at)
                ? ThrownThings.ThrowersPlayer
                : ThrownThings.NoPlayer;
    }

    /// <summary>
    /// Whether a state machine of a creature that every game runs by itself in this game leads a move that acts on this
    /// game's player, through which it tells the scene host's game every step (see <see cref="TellLedStep"/>).
    /// </summary>
    private bool LeadsMove(Fsm fsm) {
        return _ownLeaps.TryGetValue(fsm, out var leap) && leap is { Led: true, Through: false };
    }

    /// <summary>
    /// Tells the members in the room a step of a move that this game leads, in a game that follows the scene host's
    /// (see <see cref="LeadsMove"/>), which the scene host's game takes (see <see cref="TakeLedStep"/>), with the
    /// number that this game gave the move and the number of the step in it.
    /// </summary>
    private void TellLedStep(PlayMakerFSM machine, FsmState toState, ulong number, ulong step) {
        var creature = machine.gameObject;
        SharedDice.RollByName(creature, OwnCreatures.RollName(creature));
        var word = OwnCreatureUpdate(
            machine,
            new OwnStep(
                machine.Fsm.ActiveStateName, SharedDice.RollCounts(creature), creature.transform.position,
                creature.transform.localScale.x
            )
        );
        word.PartCount = OwnLedStepPart;
        word.Names = [toState.Name];
        word.Sequence = number;
        word.Key = step;
        Logger.Info(
            $"[Own creatures] '{word.ObjectPath}' goes from '{word.StateName}' to '{toState.Name}' of " +
            $"'{word.FsmName}', step {step} of move {number}, which this game leads, as the scene host's game is told"
        );
        SendToRoomMembers(word);
    }

    /// <summary>
    /// Has the creature of the scene host's game take a step of a move of another player's that the game of that
    /// player leads (see <see cref="TellLedStep"/>), into the state that it went to there, as the state machine runs,
    /// after every step of the move before it (see <see cref="TakeLedSteps"/>): one held up on the network comes after
    /// those after it, which wait for it (review of 4aae450: the muck roach, set past the state where it lets go of
    /// the player it threw, held on to them in its state machine, and its death later hurt this game's player). One of
    /// a move that the scene host's game has not met yet waits for it, and one of a move that it met and does not
    /// follow, as it did not take it up or as it is over, goes nowhere (see <see cref="MeetLedMove"/>).
    /// </summary>
    private void TakeLedStep(ClientPlayerData player, GameObject creature, CoopSaveUpdate update) {
        var place = update.ObjectPath;
        var into = update.Names[0];
        var (number, step) = (update.Sequence, update.Key);
        var told = $"'{place}' went from '{update.StateName}' to '{into}' of '{update.FsmName}', step {step} of " +
                   $"move {number} that {player.Username}'s game leads";
        if (IsSceneHost?.Invoke() != true) {
            Logger.Info($"[Own creatures] {told}, which comes here with the scene host's step");
            return;
        }

        if (MachineKeys.FindOn(creature, update.FsmName)?.Fsm is not { } fsm) {
            return;
        }

        if (_ledMoves.TryGetValue(fsm, out var move) && move.Leader == player.Id && move.Number == number) {
            move.Pending[step] = into;
            if (step != move.Next) {
                Logger.Info($"[Own creatures] {told}, which waits here for step {move.Next} before it");
                return;
            }

            TakeLedSteps(fsm, move);
            return;
        }

        if (_ledMovesMet.TryGetValue((fsm, player.Id), out var met) && met >= number) {
            Logger.Info($"[Own creatures] {told}, a move that does not go on here, in '{fsm.ActiveStateName}'");
            return;
        }

        if (!_earlyLedSteps.TryGetValue(fsm, out var early)) {
            early = [];
            _earlyLedSteps[fsm] = early;
        }

        // A step of a move that a scene host before numbered, which this game never followed, is no step of a look
        // of this game's own, which goes after it (see CoopSave.OwnSilkLooks)
        NoteSilkLook(number);
        early.Add((player.Id, number, step, into));
        Logger.Info($"[Own creatures] {told}, which comes before the move does here, and waits for it");
    }

    /// <summary>
    /// Has a state machine of the scene host's creature take the steps of a move that another game leads that came,
    /// one after another from the next one on, up to one that has not come yet or to the end of the move (see
    /// <see cref="TakeLedStep"/>).
    /// </summary>
    private void TakeLedSteps(Fsm fsm, LedMove move) {
        var place = OwnCreatures.PlaceOf(fsm.GameObject);
        while (move.Pending.Remove(move.Next, out var into)) {
            Logger.Info(
                $"[Own creatures] '{place}' goes from '{fsm.ActiveStateName}' to '{into}' of '{fsm.Name}' here, " +
                $"step {move.Next} of move {move.Number} that the player {move.Leader}'s game leads"
            );
            move.Next++;
            TakeLedStepHere(fsm, into);
            if (!_ledMoves.TryGetValue(fsm, out var still) || still != move) {
                return;
            }
        }
    }

    /// <summary>
    /// Has a state machine of the scene host's creature go into the state of a step of a move that another game leads,
    /// as it runs (see <see cref="TakeLedStep"/>). Where that state goes on by itself at once, it waits for the step
    /// that comes with, as anywhere in the move: it went on, and each of the steps that came after had it go through
    /// those states again, so that a struggle of the player in a maw was played there three times (both logs of 11-29,
    /// 20:22:19.367 in Luminary's).
    /// </summary>
    private void TakeLedStepHere(Fsm fsm, string into) {
        _ledStep = (fsm, into);
        try {
            fsm.SetStateAsItRuns(into);
        } finally {
            _ledStep = null;
        }
    }

    /// <summary>
    /// Has the scene host's game note that a state machine of a creature that every game runs by itself met a move of
    /// another player's, which it follows from now on or not (see <see cref="FollowLedMove"/>): the steps of it that
    /// came before are taken now, in their order, where it follows it, and let go of where it does not, and so are
    /// those of moves of that player's before it, whose steps never come to anything here.
    /// </summary>
    private void MeetLedMove(Fsm fsm, ushort leader, ulong number) {
        _ledMovesMet[(fsm, leader)] = number;
        if (!_earlyLedSteps.Remove(fsm, out var early)) {
            return;
        }

        var place = OwnCreatures.PlaceOf(fsm.GameObject);
        var follows = _ledMoves.TryGetValue(fsm, out var move) && move.Leader == leader && move.Number == number;
        foreach (var step in early) {
            if (step.Leader != leader || step.Number > number) {
                if (!_earlyLedSteps.TryGetValue(fsm, out var still)) {
                    still = [];
                    _earlyLedSteps[fsm] = still;
                }

                still.Add(step);
                continue;
            }

            var told = $"'{place}' went to '{step.Into}' of '{fsm.Name}', step {step.Step} of move {step.Number} of " +
                       $"the player {leader}'s, before the move came here";
            if (follows && step.Number == number) {
                Logger.Info($"[Own creatures] {told}, and goes there in its turn");
                move!.Pending[step.Step] = step.Into;
            } else {
                Logger.Info($"[Own creatures] {told}, which does not go on here");
            }
        }

        if (follows) {
            TakeLedSteps(fsm, move!);
        }
    }
}
