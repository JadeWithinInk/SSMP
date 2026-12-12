extern alias production;

using Newtonsoft.Json.Linq;
using production::SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class BayWorldCheck {
    private static JObject Resource(string name) {
        using var stream = typeof(CoopHostSync).Assembly.GetManifestResourceStream($"SSMP.Resource.{name}.json")!;
        using var reader = new StreamReader(stream);
        return JObject.Parse(reader.ReadToEnd());
    }

    public static void Run() {
        var rules = Resource("coop-host-sync").ToObject<CoopHostSyncData>()!;
        var story = Resource("coop-story-flags").ToObject<CoopStoryFlags>()!;
        if (story.Bools.Count(BayWorldState.IsMap) != 6 ||
            story.Enums.Concat(story.Strings).Any(BayWorldState.IsTravelContext) ||
            !story.Bools.Contains("UnlockedBaySubmersible") || !story.Bools.Contains("SubmersibleInstalledShells") ||
            !story.Floats.Contains(BayWorldState.Crane) || !story.Floats.Contains(BayWorldState.Landing)) {
            throw new Exception("Bay travel unlocks must sync without overwriting the local submarine exit.");
        }

        foreach (var (field, sample) in new[] {
                     (BayWorldState.Crane, 0f), (BayWorldState.Crane, 0.4375f), (BayWorldState.Crane, 1f),
                     (BayWorldState.Landing, 281f), (BayWorldState.Landing, 297.75f), (BayWorldState.Landing, 302f)
                 }) {
            if (!BayWorldState.TryRead(field, BitConverter.SingleToInt32Bits(sample), out var actual) || actual != sample) {
                throw new Exception($"Bay progress failed to round-trip {field}.");
            }
        }

        foreach (var (field, invalid) in new[] {
                     (BayWorldState.Crane, -1f), (BayWorldState.Crane, 1.1f), (BayWorldState.Crane, float.NaN),
                     (BayWorldState.Landing, 280f), (BayWorldState.Landing, 303f), (BayWorldState.Landing, float.PositiveInfinity),
                     ("health", 1f)
                 }) {
            if (BayWorldState.TryRead(field, BitConverter.SingleToInt32Bits(invalid), out _)) {
                throw new Exception($"A remote invalid value was accepted for {field}.");
            }
        }

        var world = Resource("coop-world-items");
        foreach (var scene in ((JObject) world["bools"]!).Properties().Where(p => p.Name.StartsWith("bay_"))) {
            foreach (var id in scene.Value.Values<string>()) {
                if (rules.Bools[scene.Name][id!] != "h") {
                    throw new Exception($"World mechanism has no host rule for {scene.Name}/{id}.");
                }
            }
        }

        var host = JObject.Parse("""
            {"playerData":{"BoatbugReturned":true,"Collectables":{"savedData":[
                {"Name":"Mansion Bedroom Key","Data":{"Amount":1}}]}},
             "sceneData":{"persistentBools":{"serializedList":[
                {"SceneName":"Bay_Fort_08","ID":"bay_simple_key_gate","Value":true},
                {"SceneName":"Bay_Fort_Sub","ID":"BayFortMemoryLocket","Value":true},
                {"SceneName":"Bay_04","ID":"BayReturnOnewayWall","Value":true},
                {"SceneName":"Bay_Island","ID":"Interactable Parent","Value":true},
                {"SceneName":"Bay_02","ID":"Collectable Item Pickup Egg","Value":true}]},
             "persistentInts":{"serializedList":[
                {"SceneName":"Bay_Fort_06","ID":"Bay Pirate Lever","Value":2}]}}}
            """);
        var guest = JObject.Parse("""
            {"playerData":{"BoatbugReturned":false,"Collectables":{"savedData":[
                {"Name":"Simple Key","Data":{"Amount":2}},
                {"Name":"Fort Cell Key","Data":{"Amount":1}},
                {"Name":"Bay Island Lab Key","Data":{"Amount":1}},
                {"Name":"Crest Socket Unlocker","Data":{"Amount":3}}]}},
             "sceneData":{"persistentBools":{"serializedList":[
                {"SceneName":"Bay_Mansion_Interior_Top","ID":"bay_mansion_key_gate","Value":true},
                {"SceneName":"Bay_Ship_02","ID":"One Way Wall (1)","Value":true},
                {"SceneName":"Bay_Fort_12","ID":"Geo Small Persistent","Value":true}]}}}
            """);
        var result = CoopHostSync.Merge(host, guest, rules, out _)!;
        var items = result["playerData"]!["Collectables"]!["savedData"]!;
        int? Amount(string name) => (int?) items.Single(x => (string?) x["Name"] == name)["Data"]!["Amount"];
        if (Amount("Simple Key") != 1 || Amount("Mansion Bedroom Key") != 1 || Amount("Fort Cell Key") != 0 ||
            Amount("Bay Island Lab Key") != 0 || Amount("Crest Socket Unlocker") != 4) {
            throw new Exception("Bay keys or socket unlockers were lost or duplicated.");
        }

        var scenes = result["sceneData"]!;
        var ids = scenes["persistentBools"]!["serializedList"]!.Select(x => (string?) x["ID"]).ToHashSet();
        if (!ids.Contains("BayReturnOnewayWall") || !ids.Contains("Geo Small Persistent") ||
            ids.Contains("One Way Wall (1)") || ids.Contains("Collectable Item Pickup Egg") ||
            ids.Contains("bay_mansion_key_gate") || (int?) scenes["persistentInts"]!["serializedList"]![0]!["Value"] != 2 ||
            !JToken.DeepEquals(result, CoopHostSync.Merge(host, result, rules, out _))) {
            throw new Exception("Bay world alignment or repeat join failed.");
        }

        Console.WriteLine("Bay world mechanisms, pickups, key refunds and repeat joins passed.");
    }
}
