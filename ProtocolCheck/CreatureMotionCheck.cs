extern alias production;

using HutongGames.PlayMaker;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Save;
using UnityEngine;
using CreatureMotion = production::SSMP.Game.Client.Save.CreatureMotion;

namespace ProtocolCheck;

internal static class CreatureMotionCheck {
    public static void Run() {
        var boss = new GameObject();
        var circle = boss.AddMachine("Multicircle").Fsm;
        Require(MachineKeys.SeparateControl(circle) == null, "A lone movement machine retains its body.");
        var control = boss.AddMachine("Control");
        control.Fsm.ActiveState = new FsmState("Downstab Antic");
        Require(MachineKeys.SeparateControl(circle) == null, "Uninitialized control must not take over.");
        control.Fsm.Initialized = true;
        Require(MachineKeys.SeparateControl(circle) == control.Fsm && MachineKeys.SeparateControl(control.Fsm) == null,
            "Only the controller may hold the shared body while waiting.");
        control.isActiveAndEnabled = false;
        Require(MachineKeys.SeparateControl(circle) == null, "Disabled control must not take over.");

        var idle = Step("Idle", "Idle", 59.1f);
        idle.FsmName = "Multicircle";
        Require(CreatureMotion.RepeatsStand(idle), "The auxiliary stop must leave position and speed alone.");
        idle.PartCount = 9;
        Require(!CreatureMotion.RepeatsStand(idle), "An entry snapshot must still place the creature.");
        Require(!CreatureMotion.RepeatsStand(Step("Do Slashes", "Do Slashes", 40f)) &&
                !CreatureMotion.RepeatsStand(Step("Do Slashes", "Idle", 40f)),
            "A repeated attack or its end is not a passive self-transition.");

        var states = new[] {
            "Idle", "P3 Check", "P2 Check", "CrossSlash?", "Distance Check", "Far", "Hop To Charge", "Hop Check",
            "Hop End", "Charge Antic", "Charge Break", "Charge", "Charge Crossup?", "Charge Recover"
        };
        var steps = states.Skip(1).Select((state, i) => Step(states[i], state, i switch {
            < 9 => 45.6f,
            < 11 => 43.5f,
            _ => 55.8f
        })).ToList();
        var timedOut = Skipped(steps);
        Require(timedOut.SetEquals(steps.Take(11)), "Do not restart the completed dash or lose its recovery.");
        Require(Skipped(steps.Take(11)).Count == 0, "Keep the wind-up without a confirmed dash destination.");
        var strike = Step("Max Check", "In Combo", 40.5f);
        strike.PartCount = 10;
        strike.FsmName = "Stun Control";
        steps.Insert(10, strike);
        Require(Skipped(steps).SetEquals([steps[11]]), "Do not cross the sibling hit when skipping stale travel.");

        var charge = Step("Charge Break", "Charge", 40.5f);
        var end = Step("Charge", "Charge Crossup?", 52.8f);
        foreach (var barrier in new Action<CoopSaveUpdate>[] {
                     s => s.PartCount = 9, s => s.PartCount = 10, s => s.Sequence = 1, s => s.Names.Add("tool"),
                     s => s.FsmName = "Multicircle", s => s.ObjectPath += "/Part", s => s.PartnerKey = "Other"
                 }) {
            var changed = end.Copy();
            barrier(changed);
            Require(Skipped([charge, changed]).Count == 0, "A protected step must split the movement chain.");
        }
        Require(Skipped([charge, Step("Charge", "Charge Strike", 52.8f)]).Count == 0,
            "Keep the attack that led into a grab.");
        Require(Skipped([charge, Step("Charge", "Charge", 52.8f)]).Count == 0,
            "Preserve repeats even if the same attack has moved.");
        var next = Step("Charge Crossup?", "Next Antic", 52.8f);
        Require(Skipped([charge, end, next]).SetEquals([charge]),
            "Keep the destination and the next wind-up.");
        Require(CreatureMotion.SupersededTravel([(1, charge), (2, end)], 1, charge, 3f, _ => true).Count == 0,
            "Movement cannot be confirmed by another sender.");
        Console.WriteLine("Creature motion passed: auxiliary waits, passive repeats and timed-out travel.");
    }

    private static CoopSaveUpdate Step(string from, string state, float x) => new() {
        Kind = CoopSaveUpdateKind.OwnCreature, Scene = "Song_Tower_01", ObjectPath = "Boss Scene/Lace Boss2 New",
        FsmName = "Control", PartnerKey = from, StateName = state, Values = [x, 100.5f, 1, 0, 0, 0, 0, 1, 0, 0]
    };

    private static HashSet<CoopSaveUpdate> Skipped(IEnumerable<CoopSaveUpdate> steps) =>
        CreatureMotion.SupersededTravel(steps.Select(step => ((ushort) 1, step)), 1, steps.First(), 3f,
            state => state != "Charge Strike");

    private static void Require(bool condition, string message) {
        if (!condition) {
            throw new InvalidOperationException(message);
        }
    }
}
