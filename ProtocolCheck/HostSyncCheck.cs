extern alias production;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using production::SSMP.Game.Client.Save;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class HostSyncCheck {
    public static void Run() {
        if (ModVersion.HandshakeVersion == $"{ModVersion.Short}-5mr" ||
            ModVersion.HandshakeVersion == $"{ModVersion.Short}-6mr" || ModVersion.HandshakeVersion.Length > 10) {
            throw new Exception("DLC sessions must reject the pre-DLC handshake and fit the addon field.");
        }

        var assembly = typeof(CoopHostSync).Assembly;
        using var stream = assembly.GetManifestResourceStream("SSMP.Resource.coop-host-sync.json")!;
        using var reader = new StreamReader(stream);
        var rules = JsonConvert.DeserializeObject<CoopHostSyncData>(reader.ReadToEnd())!;
        var host = JObject.Parse("""
            {"playerData":{
              "version":"1.1.33339","RevisionBreak":32850,"defeatedBayGull":true,"defeatedBlueAngel":false,
              "Bay_Fort_06_shortcut_progress":0.75,"BaySubmersibleLocation":3,"UnlockedBaySubmersible":true,
              "HasBayTownMap":true,"HasBaySeaMap":false,"PurchasedBaySimpleKey":true,"TavernDiceGameBank":8,
              "QuestCompletionData":{"savedData":[{"Name":"Bay Linecaster","Data":{"IsCompleted":true}},
                {"Name":"Courier Delivery Bay","Data":{"IsCompleted":true}}]},
              "ToolEquips":{"savedData":[{"Name":"Seafarer_v2","Data":{"IsUnlocked":true}}]},
              "Tools":{"savedData":[{"Name":"Linecaster","Data":{"IsUnlocked":true}}]},
              "Collectables":{"savedData":[{"Name":"Fort Cell Key","Data":{"Amount":1}}]}
            }}
            """);
        var guest = JObject.Parse("""
            {"playerData":{
              "version":"1.0.30000","RevisionBreak":28104,"defeatedBlueAngel":true,"HasBaySeaMap":true,
              "PurchasedBaySimpleKey":false,"TavernDiceGameBank":30,"CurrentCrestID":"Seafarer",
              "ToolEquips":{"savedData":[{"Name":"Seafarer","Data":{"IsUnlocked":true,
                "Slots":[{"EquippedTool":"Compass","IsUnlocked":true}]}}]},
              "ReelbugsDeposited":{"savedData":[{"Name":"Reelbug Kite","Data":{"IsDeposited":true}}]}
            }}
            """);
        var original = guest.DeepClone();
        var result = CoopHostSync.Merge(host, guest, rules, out var report)!;
        var data = result["playerData"]!;
        if ((string?) data["version"] != "1.1.33339" || (int?) data["RevisionBreak"] != 32850 ||
            (bool?) data["defeatedBayGull"] != true || (bool?) data["defeatedBlueAngel"] != false ||
            !report.AheadBosses.Contains("defeatedBlueAngel") || (double?) data["Bay_Fort_06_shortcut_progress"] != 0.75 ||
            (int?) data["BaySubmersibleLocation"] != 3 || (bool?) data["UnlockedBaySubmersible"] != true ||
            (bool?) data["HasBayTownMap"] != true || (bool?) data["HasBaySeaMap"] != true) {
            throw new Exception("The Bay world or previously acquired maps did not follow the merge rules.");
        }

        if (!JToken.DeepEquals(original, guest) || (bool?) data["PurchasedBaySimpleKey"] != false ||
            (int?) data["TavernDiceGameBank"] != 30 ||
            !JToken.DeepEquals(guest["playerData"]!["ReelbugsDeposited"], data["ReelbugsDeposited"]) ||
            (string?) data["QuestCompletionData"]!["savedData"]!.Single()["Name"] != "Bay Linecaster") {
            throw new Exception("Joining changed personal progress or took the host's courier job.");
        }

        if ((string?) data["CurrentCrestID"] != "Seafarer_v2" ||
            (string?) data["ToolEquips"]!["savedData"]![1]!["Data"]!["Slots"]![0]!["EquippedTool"] != "Compass" ||
            (string?) data["Tools"]!["savedData"]!.Single()["Name"] != "Linecaster" ||
            Amount(data, "Fort Cell Key") != 1 || Amount(data, "Crest Socket Unlocker") != 1 ||
            !JToken.DeepEquals(result, CoopHostSync.Merge(host, result, rules, out _))) {
            throw new Exception("Joining lost equipment or repeated a grant when joining again.");
        }

        CheckRewards(rules);
        Console.WriteLine("Bay host save sync passed.");
    }

    private static int Amount(JToken data, string name) =>
        (int?) data["Collectables"]!["savedData"]!.SingleOrDefault(entry => (string?) entry["Name"] == name)?
            ["Data"]?["Amount"] ?? 0;

    private static void CheckRewards(CoopHostSyncData rules) {
        var host = JObject.Parse("""
            {"playerData":{
              "QuestCompletionData":{"savedData":[
                {"Name":"Bay Linecaster","Data":{"IsCompleted":true,"HasBeenSeen":false}},
                {"Name":"Bay Gull Eggs","Data":{"IsCompleted":true,"HasBeenSeen":true}},
                {"Name":"Retrieve Fishing Hooks","Data":{"IsCompleted":true}},
                {"Name":"Giant Gull Hunt","Data":{"WasEverCompleted":true}},
                {"Name":"Courier Delivery Bay","Data":{"IsCompleted":true}},
                {"Name":"Bay Donation 1","Data":{"IsCompleted":true}}]},
              "Tools":{"savedData":[{"Name":"Treasure Tracker","Data":{"IsUnlocked":true}},
                {"Name":"Deep Pearl","Data":{"IsUnlocked":true}}]},
              "Collectables":{"savedData":[{"Name":"Reelbug Kite","Data":{"Amount":8}},
                {"Name":"Bay Island Lab Key","Data":{"Amount":0}}]},
              "ReelbugsDeposited":{"savedData":[{"Name":"Reelbug Kite","Data":{"IsDeposited":true}}]},
              "LinecasterToolState":2,"hasLavaLure":true,"HasLocketLure":true,"PurchasedBayTreasureTracker":true
            }}
            """);
        var guest = JObject.Parse("""
            {"playerData":{
              "QuestCompletionData":{"savedData":[
                {"Name":"Bay Linecaster","Data":{"IsAccepted":true,"HasBeenSeen":true,"CompletedCount":2}},
                {"Name":"Courier Delivery Bay","Data":{"IsAccepted":true}}]},
              "Collectables":{"savedData":[{"Name":"Rosary_Set_Large","Data":{"Amount":3}},
                {"Name":"Reelbug Kite","Data":{"Amount":1}},{"Name":"Bay Island Lab Key","Data":{"Amount":1}},
                {"Name":"Crest Socket Unlocker","Data":{"Amount":2}}]},
              "LinecasterToolState":1,"PurchasedBayTreasureTracker":false
            }}
            """);
        var merged = CoopHostSync.Merge(host, guest, rules, out var report)!;
        var data = merged["playerData"]!;
        var quests = data["QuestCompletionData"]!["savedData"]!.ToDictionary(q => (string) q["Name"]!, q => q["Data"]!);
        var tools = data["Tools"]!["savedData"]!.Where(t => (bool?) t["Data"]!["IsUnlocked"] == true)
            .Select(t => (string) t["Name"]!).ToHashSet();
        if (report.Rewards != 4 || Amount(data, "Rosary_Set_Large") != 4 ||
            Amount(data, "Rosary_Set_Huge_White") != 1 || Amount(data, "Crest Socket Unlocker") != 3 ||
            !tools.SetEquals(["Deep Pearl", "Salt Satchel"]) || Amount(data, "Bay Island Lab Key") != 0 ||
            !JToken.DeepEquals(merged, CoopHostSync.Merge(host, merged, rules, out _))) {
            throw new Exception("Missing or repeated Bay wish reward, equipment or spent key.");
        }

        if ((bool?) quests["Bay Linecaster"]["HasBeenSeen"] != true ||
            (bool?) quests["Bay Gull Eggs"]["HasBeenSeen"] != false ||
            (bool?) quests["Courier Delivery Bay"]["IsAccepted"] != true ||
            (bool?) data["PurchasedBayTreasureTracker"] != false || (int?) data["LinecasterToolState"] != 1 ||
            (bool?) data["HasLocketLure"] != true || (bool?) data["hasLavaLure"] != true ||
            Amount(data, "Reelbug Kite") != 1 || data["ReelbugsDeposited"] != null) {
            throw new Exception("Bay journal, courier, purchases or personal catches changed.");
        }
    }
}
