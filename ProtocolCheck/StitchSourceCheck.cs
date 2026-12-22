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
        var failures = new List<string>();
        var hits = new CoopHits();
        try {
            foreach (var mode in new[] {
                         "collision", "direct", "direct-v2", "salt bomb", "projectile", "fireball", "thrown", "body",
                         "terrain", "dead", "disabled", "remote", "replay", "other blow", "assist", "other skill",
                         "other state", "other event", "stale state", "stale action", "delayed", "cancel", "exception",
                         "other fighter", "detached", "offline", "nested"
                     }) Check(mode);
        } finally {
            hits.PrepareStitch();
            HeroController.instance = previousHero;
            Fsm.EventData = previousEvent;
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
            var blade = mode == "body" ? crab.gameObject : new GameObject { TestName = "Slash Hit", CreatureOwner = crab.gameObject };
            if (mode != "body") blade.transform.parent = crab.gameObject.transform;
            var attack = blade.DamageSource = new DamageHero { gameObject = blade, damageDealt = 0 };
            var sender = blade.AddMachine("hornet_multi_wounder").Fsm;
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
                case "other fighter": ((SendEventByName) send).sendEvent = new("DAMAGE"); break;
                case "detached": blade.transform.parent = null; break;
            }
            var reported = new List<DamageHero>();
            hits.SuccessfulStitch = reported.Add;
            var played = 0;
            var matching = mode is "collision" or "direct" or "direct-v2" or "nested";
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
                if (freeze.Owner != (matching ? crab.gameObject : null) || !freeze.Half || freeze.Id == 0) {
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
        }
    }
}
