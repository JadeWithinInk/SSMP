extern alias production;

using Newtonsoft.Json;
using production::SSMP.Game.Client;
using production::SSMP.Game.Client.Entity;
using HulkVictory = production::SSMP.Game.Client.BayEncounters.HulkVictory;

namespace ProtocolCheck;

internal static class BayEncounterCheck {
    private static void CheckAngelGrab() {
        const string scene = "Bay_Cave_10";
        string? Rescue(string localState, string room = scene) =>
            BayEncounters.AngelRescueState(room, localState);

        if (Rescue("Kill Hero") != "Release Hero") {
            throw new Exception("The lethal grab left Blue Angel in Grab Wait without GRAB HERO END.");
        }
        if (Rescue("Idle") != null || Rescue("Damage Cutscene") != null || Rescue("Release Hero") != null ||
            Rescue("Kill Hero", "Bay_Cave_11") != null) {
            throw new Exception("A bystander, a normal release or another room ended the grab.");
        }
        if (Rescue("Kill Hero", "bay_cave_10") != "Release Hero") {
            throw new Exception("A subsequent lethal grab did not release the player.");
        }
        string[] keep = ["SetPosition2D", "SendEventByName", "CameraStopFreeze", "HeroControllerMethods",
            "CallMethodProper", "SetMeshRenderer", "SetPlayerDataBool", "SetSpriteRenderer", "ScreenFader"];
        if (keep.Any(BayEncounters.IsAngelReleaseDamage) ||
            !BayEncounters.IsAngelReleaseDamage("DamageHeroDirectlyV3") ||
            !BayEncounters.IsAngelReleaseDamage("DamageHeroDirectlyV2")) {
            throw new Exception("The rescue must keep the release event and skip the second hit.");
        }
    }

    private static void CheckHulkDeath() {
        const string path = "Battle Scene/Wave Final/Bay Pirate Hulk Kelp Variant";
        HulkVictory Decide(string scene = "Bay_Cave_11", string actor = path, string machine = "Control",
            string from = "Hornet Dead", string by = "FINISHED", string to = "Attack Choice",
            bool hornetDead = true, bool teamWiped = true) =>
            BayEncounters.AfterHulkVictory(scene, actor, machine, from, by, to, hornetDead, teamWiped);

        var state = "Attack Choice";
        var steps = 0;
        while (steps < 2000) {
            var choosing = state == "Attack Choice";
            var next = choosing ? "Hornet Dead" : "Attack Choice";
            if (Decide(from: state, by: choosing ? "HORNET DEAD" : "FINISHED", to: next) == HulkVictory.Hold) break;
            state = next;
            steps++;
        }
        if (steps != 1 || state != "Hornet Dead") {
            throw new Exception($"A wipe should play the hulk victory once, got {steps} transitions.");
        }
        if (Decide(teamWiped: false) != HulkVictory.Resume ||
            Decide(hornetDead: false, teamWiped: false) != HulkVictory.Unchanged) {
            throw new Exception("A surviving teammate must still be able to fight after one player gives up.");
        }
        if (Decide(hornetDead: false) != HulkVictory.Unchanged || Decide(from: "Idle") != HulkVictory.Unchanged ||
            Decide(by: "HIT") != HulkVictory.Unchanged || Decide(to: "Death") != HulkVictory.Unchanged ||
            Decide(machine: "Stun Control") != HulkVictory.Unchanged || Decide(scene: "Bay_Cave_10") != HulkVictory.Unchanged ||
            Decide(actor: "Battle Scene/Wave Final/Bay Pirate Hulk") != HulkVictory.Unchanged) {
            throw new Exception("The hulk guard interrupted ordinary combat, a retry or an unrelated encounter.");
        }
    }

    public static void Run() {
        CheckAngelGrab();
        CheckHulkDeath();
        const string Smeebug = "Bay Smeebug Scene/Alive/Bay Smeebug";
        var departure = SharedStep.All.SingleOrDefault(step =>
            step.SceneName.Equals("Bay_Fort_12", StringComparison.OrdinalIgnoreCase) &&
            step.Path == Smeebug && step.FsmName == "Dialogue");
        if (departure?.StateName != "Leave Antic") {
            throw new Exception("The captain must wait for everyone before jumping away and starting the pirate waves.");
        }

        using var stream = typeof(EntityType).Assembly.GetManifestResourceStream("SSMP.Resource.entity-registry.json")!;
        using var reader = new StreamReader(stream);
        var entries = JsonConvert.DeserializeObject<List<EntityRegistryEntry>>(reader.ReadToEnd())!;

        EntityType? Match(string name, string fsm = "Control", string parent = "") =>
            entries.Where(entry => entry.HasValidType && !entry.EachGameAlone && name.Contains(entry.BaseObjectName) &&
                                   (entry.ParentName == null || parent.Contains(entry.ParentName)) &&
                                   (!entry.HasFsmFilter || entry.ContainsFsmName(fsm)))
                   .OrderByDescending(entry => entry.BaseObjectName.Length)
                   .Select(entry => (EntityType?) entry.Type).FirstOrDefault();

        if (Match("Blue Angel") != EntityType.BlueAngel || Match("Blue Angel Bubble", "Zero HP") != EntityType.BlueAngelBubble ||
            Match("Bay Pirate Hulk Kelp Variant") != EntityType.BayPirateHulkKelp ||
            Match("Bay Pirate Hulk") != EntityType.BayPirateHulk ||
            !BayEncounters.IsOrdinaryHulk("Bay Pirate Hulk (1)") || BayEncounters.IsOrdinaryHulk("Bay Pirate Hulk Kelp Variant") ||
            Match("Bay Pirate Hook Fly Kelp Variant") != EntityType.BayPirateHookFly ||
            Match("Bay Pirate Boss") != EntityType.BayPirateBoss ||
            Match("Bay Gull Small Summon Variant(Clone)") != EntityType.BayGullSmall ||
            Match("Bay Jelly Tiny Recycle Variant(Clone)") != EntityType.BayJellyTiny ||
            Match("Head", "Keep Hero Away From Head", "Sorting Group") != EntityType.BlueWhaleBoss ||
            Match("Head", "Control", "Sorting Group") != null || Match("Head", "Keep Hero Away From Head") != null ||
            Match("Woodtock Child (1)", "Behaviour") != EntityType.WoodtockChild) {
            throw new Exception("Bay entity registration lost a variant or matched a non-boss head.");
        }

        if (!BayEncounters.IsAngelRoom("Bay_Cave_10", "Boss Scene") ||
            BayEncounters.IsAngelRoom("bay_cave_11", "Boss Scene") ||
            !BayEncounters.MayJoinIntro("Unencountered") || !BayEncounters.MayJoinIntro("Encountered") ||
            BayEncounters.MayJoinIntro("Hooked Antic") || BayEncounters.MayJoinIntro("Defeated") ||
            !BayEncounters.Starts("Bay_Island_Pillars", "Bay Gull Huge").Contains(("Rest", "TOOK DAMAGE")) ||
            !BayEncounters.Starts("Bay_Treasure_Island", "Bay Pirate Boss").Contains(("Final Idle", "BATTLE START")) ||
            BayEncounters.Starts("Bay_01_Boss", "Bay Pirate Boss").Length != 0 ||
            !BayEncounters.Finished("Bay_Island_Basement_Boss", "Head", "Dead") ||
            BayEncounters.Finished("Bay_Island_Pillars", "Bay Gull Huge", "Stunned Tavern") ||
            BayEncounters.Finished("Bay_Island_Basement_Boss", "Head", "Stun Start")) {
            throw new Exception("The encounter must use the correct fight and avoid restarting an active intro.");
        }
        Console.WriteLine("Bay creatures, boss entries, local intro replay and encounter completion rules passed.");
    }
}
