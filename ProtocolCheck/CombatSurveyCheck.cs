using BepInEx;
using HutongGames.PlayMaker;
using SSMP.Logging;
using UnityEngine;

namespace ProtocolCheck {
    internal static class CombatSurveyCheck {
        private sealed class RunFSM : FsmStateAction;
        private sealed class DamageHeroDirectly : FsmStateAction;

        internal static void Run() {
            var root = Paths.BepInExRootPath;
            CheckRecording();
            if (CombatSurvey.Enabled || Paths.BepInExRootPath != root) {
                throw new InvalidOperationException("A completed survey must release the recording directory and disable sampling.");
            }
            CheckDamageGate();
            Console.WriteLine("Combat survey passed: RunFSM isolation, dormant templates, CSV escaping, cleanup and damage gates.");
        }

        private static void CheckDamageGate() {
            var gate = new DamageGate("Clam");
            var attack = new DamageHero { CanCauseDamage = true };
            if (DamageGate.Bind<object>() != null || gate.Opened(attack, true)) {
                throw new InvalidOperationException("Missing game interfaces and parry-only attacks have no damage sample.");
            }
            attack.damageDealt = 1;
            attack.collider = null;
            if (gate.Opened(attack, true)) {
                throw new InvalidOperationException("An enabled source without a collider is inconclusive.");
            }
            attack.collider = new Collider2D();
            attack.CanCauseDamage = false;
            if (gate.Opened(attack, true)) {
                throw new InvalidOperationException("A positive attack can still be cooling down.");
            }
            attack.CanCauseDamage = true;
            if (!gate.Opened(attack, true) || gate.Opened(attack, true) || gate.Opened(attack, false) ||
                !gate.Opened(attack, true)) {
                throw new InvalidOperationException("Report a single sample per observed opening.");
            }
            attack.CanCauseDamage = false;
            if (gate.Opened(attack, true)) throw new InvalidOperationException("Cooldown must close an open gate.");
            attack.CanCauseDamage = true;
            if (!gate.Opened(attack, true)) throw new InvalidOperationException("A cooldown can end without reactivation.");
        }

        private static void CheckRecording() {
            var previous = Paths.BepInExRootPath;
            var folder = Directory.CreateTempSubdirectory("ssmp-combat-survey-");
            Paths.BepInExRootPath = folder.FullName;
            try {
                CombatSurvey.Start(false);
                if (CombatSurvey.Enabled || folder.EnumerateFileSystemInfos().Any()) {
                    throw new InvalidOperationException("Disabled combat survey must not start recording.");
                }
                CombatSurvey.Start(true);
                CheckEntries();
                var quoted = new GameObject().AddMachine("Control");
                quoted.Fsm.States = [new FsmState("Idle") { Fsm = quoted.Fsm }];
                CombatSurvey.Register(quoted, "Clam,\"Goomba\"\r\nchild");
                CombatSurvey.Flush();
                var templates = Directory.GetFiles(folder.FullName, "templates.csv", SearchOption.AllDirectories).Single();
                if (!File.ReadAllText(templates).Contains(",\"Clam,\"\"Goomba\"\"\r\nchild\",Control,")) {
                    throw new InvalidOperationException("Quoted object paths must remain a single CSV field.");
                }
            } finally {
                CombatSurvey.Stop();
                Paths.BepInExRootPath = previous;
                folder.Delete(true);
            }
        }

        private static void CheckEntries() {
            var component = new GameObject().AddMachine("Control");
            var original = component.Fsm;
            var dormant = new FsmState("Grab Start", new RunFSM()) { IsInitialized = false, ActionsLoaded = false };
            component.FsmTemplate = new FsmTemplate(new Fsm { States = [dormant] });
            CombatSurvey.Register(component, "Clam Goomba");
            CombatSurvey.Flush();
            var initial = Rows("templates.csv").Single();
            if (initial["status"] != "uninitialized" || !initial["serialized_actions"].EndsWith("RunFSM") ||
                dormant.IsInitialized || dormant.ActionsLoaded) {
                throw new InvalidOperationException("Registration must leave serialized actions unloaded.");
            }

            var root = component.Fsm = new Fsm { Name = "Control", FsmComponent = component, Initialized = true };
            var run = new RunFSM { Fsm = root };
            var grab = new FsmState("Grab Start", run) { Fsm = root };
            root.States = [grab, new FsmState("Idle") { Fsm = root }];
            var nested = new Fsm { Name = "grab_hero_damage_start", FsmComponent = component, Initialized = true };
            var damage = new DamageHeroDirectly { Fsm = nested };
            var child = new FsmState("Grab Start", damage) { Fsm = nested };
            var deal = new FsmState("Deal Damage") { Fsm = nested };
            nested.States = [child, deal];

            var sibling = new GameObject().AddMachine("Control");
            var expected = new CombatMetrics.Location(component.gameObject.scene.name, initial["instance"], "Control", grab.Name);
            if (CombatSurvey.LocationOf(run.Fsm, grab.Name) != expected ||
                CombatSurvey.LocationOf(damage.Fsm, child.Name) != null ||
                CombatSurvey.LocationOf(original, grab.Name) != null ||
                CombatSurvey.LocationOf(sibling.Fsm, grab.Name) != null ||
                CombatSurvey.LocationOf(null, grab.Name) != null) {
                throw new InvalidOperationException("Action, position and wait samples require the current registered root.");
            }

            CombatSurvey.Enter(grab);
            CombatSurvey.SawLook(run, false, false);
            CombatSurvey.Enter(child);
            CombatSurvey.SawLook(damage, true, false);
            CombatSurvey.SawPlace(child, true);
            CombatSurvey.Enter(deal);
            CombatSurvey.Decision(nested, deal, "held", true, false, false, false, false, false);
            CombatSurvey.Decision(root, grab, "passed", false, false, false, false, false, false);
            CombatSurvey.Flush();

            var templates = Rows("templates.csv");
            var last = templates.Last(row => row["state"] == "Grab Start");
            if (!CombatSurvey.Enabled || templates.Count != 3 || last["instance"] != initial["instance"] ||
                last["status"] != "initialized" || last["enabled_actions"] != "RunFSM" ||
                last["looks_at_players"] != "false" || last["places_by_player"] != "" ||
                !templates.Any(row => row["state"] == "Idle")) {
                throw new InvalidOperationException($"Parent Grab Start has {last["enabled_actions"]}, " +
                    $"looks={last["looks_at_players"]}, places={last["places_by_player"]}, rows={templates.Count}.");
            }
            var transitions = Rows("transitions.csv");
            if (transitions.Count != 2 || transitions.Any(row => row["instance"] != initial["instance"] ||
                    row["to_state"] != "Grab Start" || row["count"] != "1") ||
                !transitions.Any(row => row["outcome"] == "entered") || !transitions.Any(row => row["outcome"] == "passed")) {
                throw new InvalidOperationException("Only the registered root may contribute entries and decisions.");
            }
            CombatSurvey.ClearScene();
            if (CombatSurvey.LocationOf(root, grab.Name) != null) {
                throw new InvalidOperationException("A scene change must discard previous registrations.");
            }
        }

        private static List<Dictionary<string, string>> Rows(string file) {
            var path = Directory.GetFiles(Paths.BepInExRootPath, file, SearchOption.AllDirectories).Single();
            var lines = File.ReadAllLines(path);
            var columns = lines[0].Split(',');
            return lines.Skip(1).Select(line => columns.Zip(line.Split(',')).ToDictionary()).ToList();
        }
    }
}

internal sealed class DamageHero {
    internal GameObject gameObject { get; init; } = null!;
    internal Transform transform => gameObject.transform;
    internal bool canClashTink { get; set; } = true;
    internal GlobalEnums.HazardType hazardType { get; set; } = GlobalEnums.HazardType.ENEMY;
    internal T? GetComponentInParent<T>(bool includeInactive) where T : class {
        for (var node = transform; node != null; node = node.parent) {
            if (node.gameObject.Health is T health) return health;
        }
        return null;
    }
    internal int damageDealt;
    internal Collider2D? collider = new();
    internal bool CanCauseDamage { get; set; }
}

namespace BepInEx {
    internal static class Paths {
        internal static string BepInExRootPath { get; set; } = "";
    }
}

namespace SSMP.Game {
    internal static class SteamManager {
        internal const string LocalModVersion = "test";
    }
}

namespace SSMP.Util {
    internal static class GameVersion {
        internal static string? Running => "test";
    }
}
