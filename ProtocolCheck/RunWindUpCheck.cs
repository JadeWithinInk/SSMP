using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;
using UnityEngine;

namespace ProtocolCheck;

internal static class RunWindUpCheck {
    internal static void Run() {
        var role = OwnCreatures.SceneRole;
        var resolve = ThrownThings.FigureOf;
        var scale = Time.timeScale;
        var errors = new List<string>();
        var maxOverrun = 0f;
        var stopped = 0;
        var rejected = 0;
        try {
            var hero = new GameObject();
            ThrownThings.FigureOf = (code, sender, recipient) => code == 3 && sender == 1 && recipient == 2 ? hero : null;
            foreach (var hz in new[] { 30, 60, 120 }) {
                Check(169.3f, 169.6f, 11.5f, .80f, hz, hero);
                Check(171.6f, 177.8f, 11.5f, .63f, hz, hero, received: .457f);
                Check(169.2f, 163f, -11.5f, .72f, hz, hero, received: .542f);
                Check(101f, 100f, -9f, .33f, hz, hero);
            }
            foreach (var scenario in new[] {
                         "not there", "natural stop", "away", "above", "airborne", "too far", "switched target",
                         "no target", "other roll", "own hit", "server", "sibling", "pause", "switching", "disabled",
                         "unloaded", "own way", "snapshot", "action", "other state", "other event", "other distance",
                         "slows down", "moving child", "repeated event", "different owner", "other speed", "no animator",
                         "old action target", "lost action target"
                     }) {
                Check(100.1f, 100, 11.5f, 0, 60, hero, scenario: scenario);
            }
        } finally {
            OwnCreatures.SceneRole = role;
            ThrownThings.FigureOf = resolve;
            Time.timeScale = scale;
        }
        if (errors.Count != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        Console.WriteLine($"Run to wind-up: {stopped} stops, max simulated overrun {maxOverrun:F3}, {rejected} exclusions.");

        void Check(float start, float stop, float speed, float duration, int hz, GameObject target,
            float received = 0, string? scenario = null) {
            Time.timeScale = 1;
            var peer = new CoopSave(2);
            var host = new CoopSave(1);
            peer.Role(false);
            var body = new Rigidbody2D { position = new(start, 55), linearVelocity = new(speed, 0) };
            var actor = new GameObject { AimBody = body, RunTarget = target, RunRolls = [5, 1, 8, 3] };
            var fsm = actor.AddMachine("Control").Fsm;
            var owner = new FsmOwnerDefault(actor);
            var attack = new FsmEvent("ATTACK");
            var leapClip = new tk2dSpriteAnimationClip { frames = [new(), new(), new()] };
            var windUp = new FsmState("Stomp Leap Antic",
                new SetVelocity2d { gameObject = owner, x = new("", false) },
                new Tk2dPlayAnimationWithEvents {
                    animationCompleteEvent = FsmEvent.Finished, _sprite = new() { CurrentClip = leapClip, ClipFps = 12 }
                }
            ) { Transitions = [new("Stomp Leap Aim", "FINISHED")] };
            var run = new FsmState("Run To Stomp",
                new SetVelocityByScale { gameObject = owner },
                new GetXDistance { gameObject = owner, target = new("Hero") { Value = target }, storeResult = new("Distance") },
                new FloatCompare { float1 = new("Distance"), lessThan = attack }
            ) { Transitions = [new(windUp.Name, attack.Name) { ToFsmState = windUp }, new("Tele Out 1", "TELE")] };
            fsm.States = [run, windUp];
            fsm.ActiveState = run;
            fsm.Initialized = true;
            var message = new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.OwnCreature, FsmName = "Control", PartnerKey = run.Name, StateName = windUp.Name,
                Part = 3, TargetId = 2, Values = [stop, 55, 1, 0, 0, speed, 0, 1, 2, 0], Amounts = [5, 1, 8, 4]
            };
            switch (scenario) {
                case "not there": body.position = new(99.9f, 55); break;
                case "natural stop": body.linearVelocity = default; break;
                case "away": body.linearVelocity = new(-speed, 0); break;
                case "above": message.Values[1] += 2; break;
                case "airborne": body.linearVelocity = new(speed, 8); break;
                case "too far": message.Values[0] -= 5; break;
                case "switched target": actor.RunTarget = new GameObject(); break;
                case "old action target": ((GetXDistance) run.Actions[1]).target.Value = new GameObject(); break;
                case "lost action target": ((GetXDistance) run.Actions[1]).target.Value = null; break;
                case "no target": message.Part = ThrownThings.NoPlayer; break;
                case "other roll": message.Amounts = [5, 2]; break;
                case "own hit": peer.RunLocallyAfterHit(fsm); break;
                case "server": peer.Role(true); break;
                case "sibling": peer.SiblingFirst = true; break;
                case "pause": Time.timeScale = 0; break;
                case "switching": fsm.IsSwitchingState = true; break;
                case "disabled": fsm.FsmComponent!.isActiveAndEnabled = false; break;
                case "unloaded": windUp.ActionsLoaded = false; break;
                case "own way": peer.RunLocally = false; break;
                case "snapshot": message.PartCount = 9; break;
                case "action": message.Sequence = 1; break;
                case "other state": message.PartnerKey = "Run To Stab"; break;
                case "other event": ((FloatCompare) run.Actions[2]).lessThan = new("STAB"); break;
                case "other distance": ((FloatCompare) run.Actions[2]).float1 = new("Speed"); break;
                case "slows down": ((SetVelocity2d) windUp.Actions[0]).x.Value = .1f; break;
                case "moving child": ((SetVelocityByScale) run.Actions[0]).gameObject = new(new GameObject()); break;
                case "repeated event": fsm.GlobalTransitions = [new("Other", attack.Name)]; break;
                case "different owner": ((SetVelocity2d) windUp.Actions[0]).gameObject = new(new GameObject()); break;
                case "other speed": message.Values[5] = float.PositiveInfinity; break;
                case "no animator": windUp.Actions[1].Enabled = false; break;
            }
            fsm.NativeTransition = () => {
                if (peer.ReachForTest(fsm, fsm.ActiveStateName) != message) errors.Add("Did not consume the original step.");
                body.linearVelocity = default;
            };
            var physics = 0;
            var queued = false;
            for (var tick = 0; tick <= duration * hz; tick++) {
                while ((physics + 1) * hz <= tick * 50) {
                    physics++;
                    body.position = new(body.position.x + body.linearVelocity.x * .02f, 55);
                }
                var at = body.position;
                if ((float) tick / hz < received) continue;
                if (!queued) {
                    queued = true;
                    peer.KeepForTest(fsm, host, message);
                    peer.OnRunPacket(fsm, message);
                    if (fsm.ActiveState != run) errors.Add("Re-entered the machine while enqueueing a host step.");
                }
                peer.AdvanceRun(fsm);
                if (body.position != at) errors.Add("The run snapped to the host.");
                if ((at.x - stop) * speed < 0 && fsm.ActiveState != run) errors.Add("Stopped before reaching the cue.");
            }
            if (scenario != null) {
                if (fsm.ActiveState != run || fsm.Events.Count != 0) errors.Add($"Unsafe stop: {scenario}.");
                rejected++;
            } else if (fsm.ActiveState != windUp || !fsm.Events.SequenceEqual(["ATTACK"]) ||
                Math.Abs(body.position.x - stop) > Math.Abs(speed) * .041f) {
                errors.Add($"Run {start} toward {stop} at {hz} Hz, stopped at {body.position.x:F2} in {fsm.ActiveStateName}.");
            } else {
                maxOverrun = Math.Max(maxOverrun, Math.Abs(body.position.x - stop));
                if (CoopSave.WindUpProgress(windUp, "Stomp Leap Aim") != (0f, .25f)) {
                    errors.Add("The stop lost the full wind-up before aiming.");
                }
                stopped++;
            }
        }
    }
}
