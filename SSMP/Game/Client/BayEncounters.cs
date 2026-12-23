using System;

namespace SSMP.Game.Client;

internal static class BayEncounters {
    internal const string Pirate = "Boss Scene Control/Boss Scene/Bay Pirate Boss";
    internal const string PirateIntro = Pirate + "/Final Intro NPC";
    internal const string TavernRoot = "Gull Attack Control";

    private static readonly (string, string)[] Angel = [("Dormant", "ENTER")];
    private static readonly (string, string)[] Whale = [("Dormant", "BOSS START")];
    private static readonly (string, string)[] Gull = [("Rest", "WAKE"), ("Rest", "TOOK DAMAGE")];
    private static readonly (string, string)[] Tavern = [("Ruckus", "WAKE")];
    private static readonly (string, string)[] Final = [("Final Idle", "BATTLE START")];

    private static bool Is(string scene, string name) => scene.Equals(name, StringComparison.OrdinalIgnoreCase);

    internal enum HulkVictory { Unchanged, Hold, Resume }

    internal static HulkVictory AfterHulkVictory(string scene, string path, string machine, string from, string? by,
        string to, bool hornetDead, bool teamWiped) {
        if (!hornetDead || from != "Hornet Dead" || by != "FINISHED" || to != "Attack Choice" || machine != "Control" ||
            path != "Battle Scene/Wave Final/Bay Pirate Hulk Kelp Variant" || !Is(scene, "bay_cave_11")) {
            return HulkVictory.Unchanged;
        }
        return teamWiped ? HulkVictory.Hold : HulkVictory.Resume;
    }

    internal static bool IsOrdinaryHulk(string name) => name.StartsWith("Bay Pirate Hulk", StringComparison.Ordinal) &&
        !name.StartsWith("Bay Pirate Hulk Kelp Variant", StringComparison.Ordinal);

    internal static bool InTavern(string scene) => Is(scene, "bay_island_tavern");
    internal static bool InAngelRoom(string scene) => Is(scene, "bay_cave_10");
    internal static bool IsAngelRoom(string scene, string path) => path == "Boss Scene" && InAngelRoom(scene);
    internal static string? AngelRescueState(string scene, string localCutscene) =>
        InAngelRoom(scene) && localCutscene == "Kill Hero" ? "Release Hero" : null;

    internal static bool IsAngelReleaseDamage(string action) =>
        action.StartsWith("DamageHeroDirectly", StringComparison.Ordinal);

    internal static bool MayJoinIntro(string state) => state is "Unencountered" or "Encountered";

    internal static (string, string)[] Starts(string scene, string actor) => actor switch {
        "Blue Angel" when InAngelRoom(scene) => Angel,
        "Head" when Is(scene, "bay_island_basement_boss") => Whale,
        "Bay Gull Huge" when Is(scene, "bay_island_pillars") => Gull,
        "Bay Gull Huge" when InTavern(scene) => Tavern,
        "Bay Pirate Boss" when Is(scene, "bay_treasure_island") => Final,
        _ => []
    };

    internal static bool IsEnding(string state) => state is "Dead" or "Activate Final NPC" or "Stunned Tavern";

    internal static bool Finished(string scene, string actor, string state) => (actor, state) switch {
        ("Head", "Dead") => Is(scene, "bay_island_basement_boss"),
        ("Bay Pirate Boss", "Activate Final NPC") => Is(scene, "bay_treasure_island"),
        ("Bay Gull Huge", "Stunned Tavern") => InTavern(scene),
        _ => false
    };
}
