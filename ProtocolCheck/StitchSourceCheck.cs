using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using GlobalEnums;
using SSMP.Game.Client.Save;
using UnityEngine;

namespace ProtocolCheck;

internal static class StitchSourceCheck {
    internal static void Run() {
        var previousHero = HeroController.instance;
        var previousEvent = Fsm.EventData;
        var time = Time.unscaledTime;
        var roomFreezes = GameManager.instance.RoomFreezes;
        var failures = new List<string>();
        var hits = new CoopHits();
        try {
            Time.unscaledTime = 10;
            foreach (var mode in new[] {
                         "collision", "direct", "direct-v2", "salt bomb", "projectile", "fireball", "thrown", "body", "water",
                         "terrain", "dead", "disabled", "remote", "replay", "other blow", "assist", "other skill",
                         "other state", "other event", "stale state", "stale action", "delayed", "cancel", "exception",
                         "wrong action", "detached", "offline", "nested", "prawn", "nested blast", "other template",
                         "other layer", "nonzero", "no owner"
                     }) Check(mode);
        } finally {
            hits.PrepareStitch();
            HeroController.instance = previousHero;
            Fsm.EventData = previousEvent;
            Time.unscaledTime = time;
            GameManager.instance.RoomFreezes = roomFreezes;
        }
        if (failures.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
        Console.WriteLine("Stitch sources passed: native collision, both event senders, guard filters and cleanup.");

        void Check(string mode) {
            var hero = HeroController.instance = new HeroController(new GameObject());
            var receiver = hero.silkSpecialFSM = hero.gameObject.AddMachine("Silk Specials");
            var skill = receiver.Fsm;
            var strike = new FsmState("Parry Clash");
            var way = new FsmTransition(strike.Name, "PARRIED") { ToFsmState = strike };
            skill.ActiveState = new FsmState("Parry Stance") { Transitions = [way] };
            skill.LastTransition = way;
            var crab = new HealthManager { hp = 65, hasStarted = true };
            crab.gameObject.HitstopTarget = true;
            crab.gameObject.AddMachine("Control").Fsm.ActiveState =
                new FsmState(mode == "water" ? "In Water" : "Slash") { RealStartTime = 9.6f };
            if (mode == "water") {
                crab.gameObject.AddMachine("Water Control").Fsm.ActiveState = new FsmState("JSlash Attack") { RealStartTime = 9.9f };
            }
            var blade = mode == "body" ? crab.gameObject : new GameObject { TestName = "Slash Hit", CreatureOwner = crab.gameObject };
            if (mode != "body") blade.transform.parent = crab.gameObject.transform;
            var attack = blade.DamageSource = new DamageHero { gameObject = blade, damageDealt = 0 };
            var sender = blade.AddMachine(mode == "other template" ? "Trap" : "hornet_multi_wounder").Fsm;
            blade.layer = (int) PhysLayers.ENEMY_ATTACK;
            if (mode is "prawn" or "water" or "nested blast" or "other template" or "other layer" or "nonzero" or "no owner") {
                attack.canClashTink = false;
                blade.layer = (int) PhysLayers.ENEMIES;
            }
            FsmStateAction send = mode == "direct-v2" ? new SendEventByNameV2() : new SendEventByName();
            var contact = new FsmState("Cross Stitch Parry", send);
            send.Fsm = sender;
            send.State = contact;
            sender.ActiveState = contact;
            Fsm.EventData = new FsmEventData { SentByFsm = sender, SentByState = contact, SentByAction = send };
            hits.PrepareStitch(replay: mode == "replay", remote: mode == "remote", another: mode == "other blow");
            hits.HasMembers = mode != "offline";
            switch (mode) {
                case "salt bomb": attack.damageDealt = 2; attack.canClashTink = false; break;
                case "projectile": blade.layer = (int) PhysLayers.PROJECTILES; break;
                case "fireball": blade.Fireball = new FireballProjectile(); break;
                case "thrown": blade.Thrown = true; break;
                case "terrain": attack.hazardType = HazardType.SPIKES; break;
                case "dead": crab.isDead = true; break;
                case "disabled": send.Enabled = false; break;
                case "assist": Fsm.EventData = new FsmEventData(); break;
                case "other skill": hero.silkSpecialFSM = hero.gameObject.AddMachine("Other"); break;
                case "other state": skill.ActiveState = new FsmState("Recover"); break;
                case "other event": skill.LastTransition = new(strike.Name, "FINISHED") { ToFsmState = strike }; break;
                case "stale state": sender.ActiveState = new FsmState("Idle"); break;
                case "stale action": send.Fsm = skill; break;
                case "delayed": ((SendEventByName) send).delay.Value = .1f; break;
                case "wrong action": ((SendEventByName) send).sendEvent = new("DAMAGE"); break;
                case "nested blast":
                    blade.transform.parent = new GameObject().transform;
                    blade.transform.parent.parent = crab.transform;
                    break;
                case "other layer": blade.layer = (int) PhysLayers.ENEMY_ATTACK; break;
                case "nonzero": attack.damageDealt = 1; break;
                case "no owner": blade.transform.parent = null; break;
                case "detached": blade.transform.parent = null; break;
            }
            var reported = new List<DamageHero>();
            hits.SuccessfulStitch = reported.Add;
            var played = 0;
            var matching = mode is "collision" or "direct" or "direct-v2" or "nested";
            var freezesEnemy = matching || mode is "prawn" or "water";
            var interrupted = new InvalidOperationException("Native switch failed.");
            void Enter() => hits.SwitchStitch(skill, strike, (fsm, state) => {
                played++;
                if (mode == "cancel") return;
                if (mode == "exception") throw interrupted;
                if (mode == "nested") {
                    hits.SwitchStitch(skill, strike, (inner, _) => {
                        if (hits.CurrentStitch != blade) failures.Add("Nested switch dropped its outer source.");
                    });
                }
                fsm.ActiveState = state;
                Fsm.EventData = new FsmEventData();
                var freeze = hits.FreezeStitch();
                if (freeze.Owner != (freezesEnemy ? crab.gameObject : null) || !freeze.Half || freeze.Id == 0) {
                    failures.Add($"{mode}: wrong melee owner or timing during the local freeze.");
                }
            });
            try {
                if (mode == "collision") hits.CheckStitch(hero, attack, Enter);
                else Enter();
                if (mode == "exception") failures.Add("Suppressed the original exception.");
            } catch (InvalidOperationException e) when (e == interrupted) {
            }
            if (played != 1 || (matching ? !reported.SequenceEqual([attack]) : reported.Count != 0) || !hits.Restored) {
                failures.Add($"{mode}: plays={played} reports={reported.Count} restored={hits.Restored}.");
            }
            if (freezesEnemy && hits.Freezes.TryDequeue(out var packet)) {
                if (mode == "water") CheckWaterReceiver(packet);
                else CheckReceiver(packet, crab.gameObject.name);
            }
            else if (freezesEnemy || hits.Freezes.Count != 0) failures.Add($"{mode}: unexpected freeze count.");
            hits.Freezes.Clear();
        }

        void CheckWaterReceiver(CoopHitUpdate packet) {
            var start = Time.unscaledTime;
            Time.unscaledTime += .05f;
            foreach (var scenario in new[] { "same", "multihit", "late", "land", "disabled" }) {
                var peer = new CoopHits();
                var actor = peer.PeerCreature = new HealthManager { hp = 60 }.gameObject;
                actor.HitstopTarget = true;
                actor.AddMachine("Control").Fsm.ActiveState =
                    new FsmState(scenario == "land" ? "JSlash Attack" : "In Water") {
                        RealStartTime = scenario == "land" ? 9.9f : 9.6f
                    };
                var water = actor.AddMachine("Water Control");
                water.isActiveAndEnabled = scenario != "disabled";
                water.Fsm.ActiveState = new FsmState(scenario == "multihit" ? "JSlash Multihit" : "JSlash Attack") {
                    RealStartTime = scenario == "late" ? 9f : 9.9f
                };
                peer.ReceiveFreeze(packet.Copy());
                peer.ApplyFreezes();
                if (actor.Frozen != (scenario == "same")) failures.Add($"Water attack mismatch: {scenario}.");
                peer.LeaveAttack(water.Fsm);
                if (actor.Frozen) failures.Add("Water attack did not resume.");
            }
            Time.unscaledTime = start;
        }

        void CheckReceiver(CoopHitUpdate packet, string path) {
            if (packet is not {
                Kind: CoopHitKind.Freeze, Index: 4, Responder: "creature-hitstop",
                Took: 150, Tag: "1:Slash", Hit.Length: 12
            } ||
                packet.Path != path || packet.Strike == 0 || hits.Freezes.Count != 0) {
                failures.Add("Wrong monster, timing or packet count for a parry.");
                return;
            }
            var start = Time.unscaledTime;
            foreach (var scenario in new[] {
                         "normal", "late", "another move", "other phase", "tween", "dead", "cancel", "wrong room",
                         "invalid type", "disabled", "room freeze"
                     }) {
                var peer = new CoopHits();
                var health = new HealthManager { hp = 65, hasStarted = true, isDead = scenario == "dead" };
                var actor = peer.PeerCreature = health.gameObject;
                actor.HitstopTarget = true;
                actor.Tween = scenario == "tween";
                var control = actor.AddMachine("Control").Fsm;
                control.ActiveState = new FsmState(scenario == "another move" ? "Idle" : "Slash") { RealStartTime = 9.6f };
                var copy = packet.Copy();
                if (scenario == "other phase") copy.Sets++;
                if (scenario == "wrong room") copy.Scene = "other";
                if (scenario == "invalid type") copy.Index = byte.MaxValue;
                if (scenario is "disabled" or "room freeze") peer.LocalHitstop = false;
                if (scenario == "room freeze") copy.Responder = "parry";
                var before = GameManager.instance.RoomFreezes;
                Time.unscaledTime = start + (scenario == "late" ? .16f : .05f);
                peer.ReceiveFreeze(copy);
                if (GameManager.instance.RoomFreezes - before != (scenario == "room freeze" ? 1 : 0)) {
                    failures.Add($"Unexpected room freeze: {scenario}.");
                }
                peer.ApplyFreezes();
                var active = scenario is "normal" or "cancel";
                if (actor.Frozen != active) failures.Add($"Wrong peer pause: {scenario}.");
                var until = peer.HoldUntil(actor);
                Time.unscaledTime += .02f;
                peer.ReceiveFreeze(copy);
                if (peer.HoldUntil(actor) != until) failures.Add($"Duplicate refreshed pause: {scenario}.");
                if (active && (until == null || Math.Abs(until.Value - (start + .15f)) > .001f)) {
                    failures.Add("The peer replayed the full freeze instead of the remaining 100ms.");
                }
                if (scenario == "cancel") peer.LeaveAttack(control);
                else Time.unscaledTime = start + .151f;
                peer.ApplyFreezes();
                if (actor.Frozen) failures.Add($"Held the enemy too long: {scenario}.");
                Time.unscaledTime = start;
            }
        }
    }
}
