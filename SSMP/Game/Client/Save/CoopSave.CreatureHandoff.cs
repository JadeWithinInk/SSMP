using System.Collections.Generic;
using HutongGames.PlayMaker;
using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

using Fsm = HutongGames.PlayMaker.Fsm;

internal partial class CoopSave {
    private bool StartsOwnMachine(Fsm fsm, FsmState state) {
        if (fsm.LastTransition != null || fsm.ActiveState != state) return false;
        if (fsm.IsSwitchingState) _heldOwnSteps.Remove(fsm);
        return true;
    }

    /// <summary>
    /// The state machines of creatures that every game runs by itself that wait here for a step of the scene host's,
    /// with the state each waits in (see OnOwnCreatureStep).
    /// </summary>
    private readonly Dictionary<Fsm, string> _heldOwnSteps = new();

    /// <summary>
    /// The steps of the scene host's, with whose game they came from, that a state machine of a creature that every
    /// game runs by itself gets to here by itself from where it is, or is told to go to once another one of its
    /// creature gets to a step of its own (see <see cref="ToldOnTheWay"/>), or holds behind an earlier step of a
    /// sibling machine. Entries retain the sender and whether the step was reachable locally when it arrived.
    /// </summary>
    private readonly Dictionary<Fsm, Queue<(ClientPlayerData Player, CoopSaveUpdate Step, bool ByItself)>>
        _keptOwnSteps = new();

    /// <summary>
    /// Lets the creatures that wait here for a step of the scene host's go on once this game runs the room, as the
    /// scene host left it: each takes its state again, which decides once more where it goes. What it waited at had
    /// told it once, like a roll of its next move, and would not again.
    /// </summary>
    private void UpdateOwnCreatureHolds() {
        if (_heldOwnSteps.Count == 0 ||
            !SceneAuthority.CanResumeHeldCreatures(_netClient.IsConnected, OwnCreatures.SceneRole?.Invoke())) {
            return;
        }

        var generation = _creatureReplayGeneration;
        using var pending = CreatureReplaySnapshot.Copy(_heldOwnSteps);
        foreach (var pair in pending.Items) {
            if (generation != _creatureReplayGeneration) {
                return;
            }

            if (!CreatureReplaySnapshot.IsCurrent(_heldOwnSteps, pair)) {
                continue;
            }

            var fsm = pair.Key;
            var component = fsm.FsmComponent;
            if (component == null || fsm.ActiveStateName != pair.Value ||
                fsm.Host == null && !ReferenceEquals(component.Fsm, fsm)) {
                _heldOwnSteps.Remove(fsm);
                continue;
            }

            if (!component.isActiveAndEnabled || !fsm.Active || fsm.IsSwitchingState) continue;
            _heldOwnSteps.Remove(fsm);
            Logger.Info(
                $"[Own creatures] '{component.gameObject.name}' takes '{pair.Value}' of '{fsm.Name}' again by " +
                "itself, as this game runs the room now"
            );
            fsm.SetStateAsItRuns(pair.Value);
        }
    }

    /// <summary>
    /// A state machine got by itself to the state of a step of the scene host's that it kept, which goes, with those
    /// before it: the step, or null if it kept none.
    /// </summary>
    private CoopSaveUpdate? ReachKeptStep(Fsm fsm, string stateName) {
        if (!_keptOwnSteps.TryGetValue(fsm, out var kept)) {
            return null;
        }

        var skipped = 0;
        foreach (var pending in kept) {
            if (pending.Step.StateName == stateName) {
                break;
            }

            skipped++;
        }

        if (skipped == kept.Count) {
            return null;
        }

        for (var i = 0; i < skipped; i++) {
            kept.Dequeue();
        }

        var step = kept.Dequeue().Step;
        if (kept.Count == 0) {
            _keptOwnSteps.Remove(fsm);
        }

        return step;
    }
}
