using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Entity;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    /// <summary>
    /// The state machines of creatures that every game runs by itself that play a catch of another player's, with the
    /// states of the catch, what is kept off this game's player meanwhile and the state that the catch came from (see
    /// <see cref="KeepOut"/>).
    /// </summary>
    private readonly Dictionary<Fsm, (HashSet<FsmState> States, List<FsmStateAction> Muted, FsmState From)> _keptOut =
        new();

    /// <summary>
    /// The other state machines of creatures that every game runs by itself that a catch of another player tells to do
    /// something, with the states it tells them into and what is kept off this game's player in those (see
    /// <see cref="KeepOutTold"/>).
    /// </summary>
    private readonly Dictionary<Fsm, (HashSet<FsmState> States, List<FsmStateAction> Muted)> _keptOutTold = new();

    /// <summary>
    /// The actions of a catch of another player that go by the figure of the player caught meanwhile, with the field
    /// that named this game's player and what it held (see <see cref="KeepOffLocalPlayer"/>).
    /// </summary>
    private readonly Dictionary<FsmStateAction, (System.Reflection.FieldInfo Field, object? Before)> _pointedAtCaught =
        new();

    private static bool IsBarnakControl(Fsm fsm) =>
        fsm.Name == "Control" && fsm.GameObject.name.StartsWith("Swamp Barnacle", System.StringComparison.Ordinal);

    /// <summary>
    /// Whether a grab takes a state machine to a state (see <see cref="GrabEvents"/>).
    /// </summary>
    private static bool IsGrabState(Fsm fsm, FsmState state) {
        return fsm.GlobalTransitions.Any(
                   transition => transition.ToState == state.Name && IsGrabEvent(fsm, transition.EventName)
               ) ||
               fsm.States.Any(
                   from => from.Transitions.Any(
                       transition => transition.ToState == state.Name && IsGrabWay(from, transition)
                   )
               );
    }

    private void UpdateCatchProtection(Fsm fsm, FsmState toState, bool fromHost = false) {
        bool? localCatch = null;
        bool CaughtHere() => localCatch ??= CatchesLocalPlayer(fsm, toState, fsm.GameObject);

        if (_keptOutTold.TryGetValue(fsm, out var told) &&
            (!told.States.Contains(toState) || GoesAfterLocalPlayer(fsm.GameObject) || CaughtHere())) {
            var protectedDirectly = _keptOut.TryGetValue(fsm, out var direct);
            foreach (var action in told.Muted) {
                if (protectedDirectly && RetainAction(action, direct.States, direct.Muted)) continue;
                LetLocalPlayerBackIn(action);
            }

            _keptOutTold.Remove(fsm);
            Logger.Info(
                $"[Own creatures] '{OwnCreatures.PlaceOf(fsm.GameObject)}' goes to '{toState.Name}' of '{fsm.Name}', " +
                "out of what a catch of another player told it"
            );
        }

        var wasProtected = _keptOut.TryGetValue(fsm, out var kept);
        if (wasProtected &&
            (CaughtHere() || !kept.States.Contains(toState) && !KeepOutOfTheAftermath(fsm, toState, kept))) {
            var protectedByLink = _keptOutTold.TryGetValue(fsm, out var linked);
            foreach (var action in kept.Muted) {
                if (protectedByLink && RetainAction(action, linked.States, linked.Muted)) continue;
                LetLocalPlayerBackIn(action);
            }

            _keptOut.Remove(fsm);
            Logger.Info(
                $"[Own creatures] '{OwnCreatures.PlaceOf(fsm.GameObject)}' is through the catch in '{fsm.Name}' and " +
                $"goes to '{toState.Name}'"
            );
        }

        if (_keptOut.ContainsKey(fsm)) {
            return;
        }

        if ((wasProtected || fromHost) && toState.Name == "Kill Hornet" && IsBarnakControl(fsm)) {
            KeepOut(fsm, toState);
            return;
        }

        if (CatchStateOf(fsm, toState) is not { } catchState) {
            return;
        }

        var replayedGrab = (fromHost || _ledMoves.TryGetValue(fsm, out var move) && move.States.Contains(toState) &&
                               !CaughtHere()) && IsGrabState(fsm, catchState);
        if (!replayedGrab && (GoesAfterLocalPlayer(fsm.GameObject) || CaughtHere() ||
            CatchStateOf(fsm, fsm.ActiveState) is { } inCatch && MoveOf(fsm, inCatch).Contains(toState))) {
            return;
        }

        KeepOut(fsm, catchState);
        FollowGrab(fsm, catchState);
    }

    private static bool RetainAction(FsmStateAction action, HashSet<FsmState> states, List<FsmStateAction> muted) {
        if (muted.Contains(action)) return true;
        if (action.State is { } owner) {
            if (!states.Contains(owner)) return false;
        } else {
            foreach (var state in states) {
                if (!state.ActionsLoaded || System.Array.IndexOf(state.Actions, action) < 0) continue;
                muted.Add(action);
                return true;
            }
            return false;
        }
        muted.Add(action);
        return true;
    }

    /// <summary>
    /// Keeps off this game's player what a state machine of a creature that every game runs by itself does to the
    /// player it caught, as it goes into a catch of another player, of which the given state is the first, until it is
    /// through the move of the catch (see <see cref="MoveOf"/>): the knight, as it held another
    /// player for its blows, pulled this game's player up to it too. So is what it does to the player whose silk it
    /// looks at, in the move from the look (see CoopSave.OwnSilkLooks), and its putting out of the note of a grab of
    /// this game's player that it did not take yet (see <see cref="GrabNotesPutOutIn"/>).
    /// </summary>
    private void KeepOut(Fsm fsm, FsmState toState) {
        var states = MoveOf(fsm, toState);
        var muted = PlayersOwnIn(fsm, states);
        var notes = GrabNotesPutOutIn(fsm, states);
        muted.AddRange(notes);
        foreach (var action in muted) {
            KeepOffLocalPlayer(action);
        }

        _keptOut[fsm] = (states, muted, fsm.ActiveState!);
        Logger.Info(
            $"[Own creatures] '{OwnCreatures.PlaceOf(fsm.GameObject)}' goes into '{toState.Name}' of '{fsm.Name}', a " +
            $"catch of another player, with {muted.Count} of what it does to the player caught kept off the local " +
            "player" + (notes.Exists(note => ((SetBoolValue) note).boolVariable.Value)
                ? ", and the note of a grab of the local player that it did not take yet, which it takes after it"
                : "")
        );

        // What it tells its other state machines in the catch, which they go into here too, as it tells them here or
        // as the scene host's step of theirs comes
        foreach (var state in states) {
            foreach (var action in state.Actions) {
                if (!action.Enabled && !muted.Contains(action)) {
                    continue;
                }

                foreach (var (other, into) in Entity.Action.FsmReader.StatesToldBy(action)) {
                    KeepOutTold(other, into);
                }
            }
        }
    }

    /// <summary>
    /// Keeps an action that is this game's player's own off them while a creature that every game runs by itself plays
    /// a catch of another player: one with which it takes where the player is, or puts its own things at them, goes by
    /// the figure of the player it goes after, the one caught (see Entity.Action.FsmReader.PointAtFigure), and any
    /// other is switched off. The conch fly that drills along the player it caught took where the player was with an
    /// action that was switched off, drilled to the corner of the world and flew back from there, 92 away (Luminary's
    /// log of 11-29, 15:18:02.168; USER "这个小螺蝇好像有bug").
    /// </summary>
    private void KeepOffLocalPlayer(FsmStateAction action) {
        if (_pointedAtCaught.ContainsKey(action)) return;
        if (action.Fsm?.GameObject is { } creature && GamePatcher.TargetOf(creature) is { } caught &&
            !(HeroController.SilentInstance is { } hero && caught == hero.gameObject) &&
            Entity.Action.FsmReader.PointAtFigure(action, caught) is { } pointed) {
            _pointedAtCaught[action] = pointed;
            return;
        }

        action.Enabled = false;
    }

    /// <summary>
    /// Lets an action that was kept off this game's player in a catch of another player (see
    /// <see cref="KeepOffLocalPlayer"/>) back at them.
    /// </summary>
    private void LetLocalPlayerBackIn(FsmStateAction action) {
        if (_pointedAtCaught.Remove(action, out var pointed)) {
            Entity.Action.FsmReader.PointBack(action, pointed.Field, pointed.Before);
            return;
        }

        action.Enabled = true;
    }

    /// <summary>
    /// What a state machine of a creature does to this game's player in the given states (see
    /// Entity.Action.FsmReader.PlayersOwnActionsOf), and the templates that it runs on the player there and
    /// waits to end besides, which are left running as actions that may send it on: the scissors that snap at the
    /// player run the game's grab so, which hurts the player and holds them, and played for another player's grab they
    /// would have grabbed this game's player too. In a catch of another player where it goes on is the scene host's or
    /// the leading game's, not the end of a template here.
    /// </summary>
    private static List<FsmStateAction> PlayersOwnIn(Fsm fsm, HashSet<FsmState> states) {
        var found = Entity.Action.FsmReader.PlayersOwnActionsOf(fsm).FindAll(
            action => states.Contains(action.State)
        );
        foreach (var state in states) {
            foreach (var action in state.Actions) {
                if (action.Enabled && !found.Contains(action) &&
                    Entity.Action.FsmReader.RunsSomethingOnThePlayer(action)) {
                    found.Add(action);
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Keeps off this game's player what a catch of another player tells another state machine of the creature to do
    /// to the player caught, in the states of the move that it tells it into, until it goes out of them: the knight's
    /// that puts the player it let go of back inside its arena, at where it has the player it goes after, put
    /// Luminary where it had let the user go, 12 units off, as the scene host's step of it came (her log of 11-19,
    /// 20:39:19.792; USER "还有我朋友有一次角色瞬移了"). Not into a catch of that state machine's own, which keeps itself
    /// (see <see cref="KeepOut"/>). Every move that the catch tells it into is kept so, as one: the handmaiden's spin
    /// tells its suck to start and to stop, and only the first of these that came up was kept, which was now the one
    /// and now the other (see CoopSave.OwnSilkLooks).
    /// </summary>
    private void KeepOutTold(Fsm fsm, FsmState into) {
        if (_keptOut.ContainsKey(fsm) || CatchStateOf(fsm, into) != null ||
            _keptOutTold.TryGetValue(fsm, out var kept) && kept.States.Contains(into)) {
            return;
        }

        var states = MoveOf(fsm, into);
        var muted = PlayersOwnIn(fsm, states);
        if (muted.Count == 0) {
            return;
        }

        foreach (var action in muted) {
            KeepOffLocalPlayer(action);
        }

        if (_keptOutTold.TryGetValue(fsm, out var told)) {
            told.States.UnionWith(states);
            foreach (var action in muted) {
                if (!told.Muted.Contains(action)) told.Muted.Add(action);
            }
        } else {
            _keptOutTold[fsm] = (states, muted);
        }

        Logger.Info(
            $"[Own creatures] '{OwnCreatures.PlaceOf(fsm.GameObject)}' may be told into '{into.Name}' of " +
            $"'{fsm.Name}' by a catch of another player, with {muted.Count} of what it does there kept off the local " +
            "player"
        );
    }
}
