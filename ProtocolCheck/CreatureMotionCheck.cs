extern alias production;

using HutongGames.PlayMaker;
using production::SSMP.Networking.Packet.Data;
using SSMP.Game.Client.Save;
using UnityEngine;
using CreatureMotion = production::SSMP.Game.Client.Save.CreatureMotion;
using PlayerReads = production::SSMP.Game.Client.Entity.Action.FsmReader.PlayerReads;

namespace ProtocolCheck;

internal static class CreatureMotionCheck {
    public static void Run() {
        GuideMotionCheck.Run();
        ThrowCadenceCheck.Run();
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
        Require(CreatureMotion.SupersededTravel([(1, charge), (2, end)], charge, 3f, _ => true).Count == 0,
            "Movement cannot be confirmed by another sender.");
        var earlier = charge.Copy();
        earlier.PlayerId = 2;
        var following = end.Copy();
        following.PlayerId = 1;
        Require(Skipped([earlier, following]).Count == 0,
            "The last sender cannot confirm a previous host's movement during catch replay.");
        var leadIn = Step("Idle", "Charge Break", 20f);
        leadIn.PlayerId = 2;
        var laterCharge = charge.Copy();
        laterCharge.PlayerId = 1;
        Require(CreatureMotion.SupersededTravel([(2, leadIn), (1, laterCharge), (1, following)],
                leadIn, 3f, _ => true).SetEquals([laterCharge]),
            "A new sender's own destination still confirms its completed charge.");
        var unrelated = Step("Turn", "Recover", 44f);
        unrelated.PlayerId = 1;
        var returned = following.Copy();
        returned.PlayerId = 2;
        Require(CreatureMotion.SupersededTravel([(2, earlier), (2, returned)], earlier, 3f, _ => true)
                .SetEquals([earlier]) &&
            CreatureMotion.SupersededTravel([(2, earlier), (1, unrelated), (2, returned)],
                earlier, 3f, _ => true).Count == 0,
            "Returning to an earlier sender must not reconnect two movement fragments.");
        CheckCatchReplay();
        CheckFlight();
        CheckBayAttacks();
        CheckWindUpReplay();
        CreatureWindUpCheck.Run();
        RunWindUpCheck.Run();
        Console.WriteLine("Creature motion passed: flight, auxiliary attacks, crossup, catch replay and travel.");
    }

    private static void CheckWindUpReplay() {
        foreach (var names in new[] {
                     new[] { "Stomp Leap Antic", "Stomp Leap Aim", "Leap", "In Air", "Stomp Antic", "Stomp" },
                     new[] { "Stab Antic", "Slash Combo 1", "Slash Combo 2", "Slash Combo 3" },
                     new[] { "To Patrol V", "Patrol Antic", "Spikes Out 1", "Spikes Out 2" },
                     new[] { "Noise Alert", "Return", "Idle", "Antic", "Charge Start", "Charge" },
                     new[] { "Force L?", "Downstab Antic", "Dstab Angle", "Downstab" }
                 }) {
            var pending = names.Select((name, i) => (Sender: (ushort) 1,
                Step: Step(i == 0 ? "Start" : names[i - 1], name, name == "Stomp Antic" || name == "Stomp" ? 8 : 1)
            )).ToArray();
            var skipped = Skipped(pending.Select(item => item.Step));
            var warning = pending.Last(item => item.Step.StateName.EndsWith("Antic", StringComparison.Ordinal)).Step;
            var last = pending[^1].Step;
            var attack = pending[Array.FindLastIndex(pending, item => item.Step == warning) + 1].Step;
            warning.Part = 1;
            attack.Part = 2;
            var (through, exit) = CreatureMotion.ReplayThrough(pending, skipped, name => name == last.StateName);
            Require(through == warning, $"Replay ran through {through.StateName} instead of stopping at {warning.StateName}.");
            Require(exit == attack && exit.Part == 2, "The first attack may switch targets after its warning.");
            Require(CreatureMotion.ReplayThrough(pending, skipped, _ => false).Exit == null,
                "A harmless or completed move must not be delayed.");
            skipped.Add(warning);
            Require(CreatureMotion.ReplayThrough(pending, skipped, _ => true).Exit == null,
                "A superseded warning cannot restart its attack.");
        }

        var windUp = Step("In Air", "Stomp Antic", 1);
        var hit = Step("Stomp Antic", "Stomp", 1);
        const float duration = 4f / 12f;
        Require(Enumerable.Range(0, 120).All(_ => CreatureMotion.WaitForWindUp(hit, 0f, duration, 10f)) &&
                CreatureMotion.WaitForWindUp(hit, .1f, duration, 10.1f),
            "A pause or slowdown must not consume the warning in real time.");
        Require(!CreatureMotion.WaitForWindUp(hit, duration, duration, 10.34f) &&
                !CreatureMotion.WaitForWindUp(hit, .1f, duration, 10.6f) && hit.Copy().WindUpUntil == null,
            "The original exit or a stalled clip must release the queued attack.");
        var land = Step("Stomp", "Stomp Land", 6);
        Require(CreatureMotion.ReplayThrough([(1, windUp), (1, hit), (1, land)], Skipped([windUp, hit, land]),
                name => name == "Stomp").Through == land, "A confirmed landing must not replay an expired stomp.");
        Require(CreatureMotion.ReplayThrough([(1, windUp), (2, hit)], null, _ => true).Exit == null,
            "Different hosts cannot supply halves of an attack.");
        var oldWarning = windUp.Copy();
        oldWarning.PlayerId = 2;
        Require(CreatureMotion.ReplayThrough([(1, oldWarning), (1, hit)], null, _ => true).Exit == null,
            "A leap's latest host cannot relabel a previous host's warning.");
        foreach (var change in new Action<CoopSaveUpdate>[] {
                     s => s.PartCount = 10, s => s.Sequence = 1, s => s.FsmName = "Stun Control", s => s.Names.Add("tool"),
                     s => s.ObjectPath += "/Part", s => s.Scene = "elsewhere", s => s.PartnerKey = "Other"
                 }) {
            var changed = hit.Copy();
            change(changed);
            Require(CreatureMotion.ReplayThrough([(1, windUp), (1, changed)], null, _ => true).Exit == null,
                "An interruption or unrelated step must split the chain.");
        }
    }

    private static void CheckBayAttacks() {
        var fire = Step("Antic", "Fire", 49.7f);
        fire.Values[3] = 275.94f;
        fire.ObjectPath = "Bay Jelly Tiny (7)";
        var launch = CreatureMotion.LaunchRotation("Antic", fire, 0f);
        var reads = PlayerReads.Contains("GetPosition2d") && PlayerReads.Contains("GetPosition2D");
        Require(launch == fire.Values[3] && reads,
            $"Bay attacks must use the host's launch rotation ({launch}) and treat Tele X as a read ({reads}).");
        Require(PlayerReads.Contains("GetPosition") && !PlayerReads.Contains("SetPosition2d"),
            "Reading a player's position must not exempt an action moving the player.");
        Require(CreatureMotion.LaunchRotation("Antic", fire, 0.03f, 270f) == fire.Values[3] &&
                CreatureMotion.LaunchRotation("Antic", fire, 0.30f, 270f) == null &&
                CreatureMotion.LaunchRotation("Antic", fire, 0.03f, 93.18f) == null &&
                CreatureMotion.LaunchRotation("Antic", fire, 0f, 93.18f) == null,
            "An in-flight jelly may only make small corrections at launch, never reverse direction.");
        foreach (var invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity }) {
            Require(CreatureMotion.LaunchRotation("Antic", fire, invalid, 270f) == null &&
                    CreatureMotion.LaunchRotation("Antic", fire, .03f, invalid) == null,
                "Invalid timing and local angles must not allow a correction.");
            fire.Values[3] = invalid;
            Require(CreatureMotion.LaunchRotation("Antic", fire, 0f) == null, "Invalid host angle.");
            fire.Values[3] = 275.94f;
        }
        fire.Values[3] = 359f;
        Require(CreatureMotion.LaunchRotation("Antic", fire, .03f, 1f) == 359f, "Angles wrap around zero.");
        Require(CreatureMotion.LaunchRotation("Antic", Step("Antic", "Fire", 50f), 0f) == null &&
                CreatureMotion.LaunchRotation("Idle", fire, 0f) == null,
            "Unrelated attacks and other entrances must retain their own orientation.");
        fire.PartCount = 9;
        Require(CreatureMotion.LaunchRotation("Antic", fire, 0f) == null,
            "Entry snapshots are not new attacks.");
    }

    private static void CheckFlight() {
        var animation = Step("Flying Back", "Flying Forward", 152.2f);
        animation.FsmName = "Fly Anim";
        Require(CreatureMotion.IsAuxiliary("Fly Anim", animation, true),
            "A flight animation must not pull the body 12.73 units out of a local attack.");
        Require(!CreatureMotion.IsAuxiliary("Fly Anim", animation, false) &&
                !CreatureMotion.IsAuxiliary("Control", animation, true),
            "Keep placement for joining players and real movement steps.");

        var turn = Step("Point A", "Point B", 355.1f);
        var reverse = Step("Point B", "Point A", 381.9f);
        var chase = Step("Fly To Shoot", "Shoot Antic", 42f);
        var choice = Step("Fly Aggro", "Attack Type", 156.9f);
        var landing = Step("Leap Attack", "Leap Slash 1", 157f);
        Require(CreatureMotion.ContinuesFlight("Bay Gull Small (4)", turn) &&
                CreatureMotion.ContinuesFlight("Bay Gull Small (4)", reverse) &&
                CreatureMotion.ContinuesFlight("Bay Pirate Cannon (1)", chase) &&
                CreatureMotion.ContinuesFlight("Bay Pirate Hook Fly Kelp Variant", choice),
            "A late gull turn or chase change must not pull a visible flyer to the host.");
        Require(!CreatureMotion.ContinuesFlight("Bay Pirate Cannon (1)", Step("Shoot Antic", "Shoot", 42f)) &&
                !CreatureMotion.ContinuesFlight("Bay Pirate Hook Fly Variant", landing) &&
                !CreatureMotion.ContinuesFlight("Walker", turn),
            "Preserve actual attacks and non-flying patrols.");
        turn.PartCount = 9;
        chase.PartCount = 10;
        choice.FsmName = "Other";
        Require(!CreatureMotion.ContinuesFlight("Bay Gull Small (4)", turn) &&
                !CreatureMotion.ContinuesFlight("Bay Pirate Cannon (1)", chase) &&
                !CreatureMotion.ContinuesFlight("Bay Pirate Hook Fly Variant", choice),
            "Flight exceptions only apply to ordinary control steps, not entry snapshots, hits or sibling machines.");
    }

    private static void CheckCatchReplay() {
        var slash = Step("Do Slashes", "Do Slashes", 61.4f);
        Require(CreatureMotion.IsAuxiliary("Multicircle", slash, true) &&
                !CreatureMotion.IsAuxiliary("Control", slash, true) &&
                !CreatureMotion.IsAuxiliary("Multicircle", slash, false),
            "Only the slash effect must give up the body, not entry placement or the movement controller.");
        var reversal = Step("Crossup Antic", "Charge", 52.6f);
        CoopSaveUpdate[] queued = [
            Step("Charge", "Charge Crossup?", 55.2f), Step("Charge Crossup?", "Cross To J Slash?", 55.2f),
            Step("Cross To J Slash?", "Crossup Antic", 55.2f), reversal
        ];
        (string? From, string State)[] played = [
            ("Charge Break", "Charge"), ("Charge", "Charge Strike"), ("Charge Strike", "Combo Strike Finisher"),
            ("Combo Strike Finisher", "Pose"), ("Pose", "Idle")
        ];
        var source = new production::SSMP.Game.Client.ClientPlayerData { Id = 1, Username = "source" };
        Require(CreatureMotion.ReplayStart(queued.Select(step => (source, step)).ToList(), played, name => name == "Charge") == 0,
            "The previous charge must not consume the crossup.");
        Require(CreatureMotion.ReplayStart([(source, reversal), (source, reversal.Copy())],
            [("Crossup Antic", "Charge")], _ => true) == 1,
            "Each local entrance can only consume one occurrence.");
        Require(CreatureStepOrder.FindLocalStep(played, "Charge", x => x.State, _ => true, _ => true,
            x => CreatureMotion.SameEntrance(x.From, reversal)) == -1,
            "Neither the roll count nor a local hit identifies the return dash.");
        Require(Skipped(queued).Count == 0, "A live reversal still needs its native turn.");
        foreach (var host in new[] { -1f, 1f }) {
            foreach (var localFlip in new[] { true, false }) {
                var before = CreatureMotion.FacingBeforeExit(host, true, localFlip);
                Require((localFlip ? -before : before) == -host, "The return dash must flip exactly once.");
                var normal = CreatureMotion.FacingBeforeExit(host, false, localFlip);
                Require((localFlip ? -normal : normal) == host, "An ordinary dash must keep the host's direction.");
            }
        }

        var recovered = Step("Pose Lean", "Idle", 47.9f);
        Require(CreatureMotion.AlreadySettled("Idle", recovered) &&
                !CreatureMotion.AlreadySettled("Charge", reversal), "Resume idle without re-entering it.");
        recovered.PartCount = 9;
        Require(!CreatureMotion.AlreadySettled("Idle", recovered), "Keep a late joiner's position.");
        var states = new[] {
            "Charge", "Charge Crossup?", "Cross To J Slash?", "Force J Slash", "J Slash Antic", "J Slash M Antic",
            "J Slash Petals?", "J Slash Multi", "Force R?", "Force L?", "Downstab Antic"
        };
        var jump = states.Skip(1).Select((state, i) => {
            var step = Step(states[i], state, i < 7 ? 45.3f : 51.4f);
            if (i >= 7) step.Values[1] = 106.7f;
            return step;
        }).ToList();
        Require(Skipped(jump).SetEquals(jump.Take(7)),
            "Skip the stale step from before the catch and the completed jump, keeping aim and dive preparation.");
    }

    private static CoopSaveUpdate Step(string from, string state, float x) => new() {
        Kind = CoopSaveUpdateKind.OwnCreature, Scene = "Song_Tower_01", ObjectPath = "Boss Scene/Lace Boss2 New",
        FsmName = "Control", PartnerKey = from, StateName = state, Values = [x, 100.5f, 1, 0, 0, 0, 0, 1, 0, 0]
    };

    private static HashSet<CoopSaveUpdate> Skipped(IEnumerable<CoopSaveUpdate> steps) =>
        CreatureMotion.SupersededTravel(steps.Select(step => ((ushort) 1, step)), steps.First(), 3f,
            state => state != "Charge Strike");

    private static void Require(bool condition, string message) {
        if (!condition) {
            throw new InvalidOperationException(message);
        }
    }
}
