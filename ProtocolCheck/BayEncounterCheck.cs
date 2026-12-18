extern alias production;

using Newtonsoft.Json;
using production::SSMP.Game.Client;
using production::SSMP.Game.Client.Entity;

namespace ProtocolCheck;

internal static class BayEncounterCheck {
    public static void Run() {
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
