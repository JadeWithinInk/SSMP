extern alias production;

using HutongGames.PlayMaker;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using production::SSMP.Game.Client.Save;
using production::SSMP.Util;
using Session = global::SSMP.Game.Client.Save.CoopSave;

namespace ProtocolCheck;

internal static class HostSyncCheck {
    public static void Run() {
        if (ModVersion.HandshakeVersion == $"{ModVersion.Short}-5mr" ||
            ModVersion.HandshakeVersion == $"{ModVersion.Short}-6mr") {
            throw new Exception("DLC sessions must reject the pre-DLC handshake and its old save format.");
        }

        var assembly = typeof(CoopHostSync).Assembly;
        using var stream = assembly.GetManifestResourceStream("SSMP.Resource.coop-host-sync.json")!;
        using var reader = new StreamReader(stream);
        var rules = JsonConvert.DeserializeObject<CoopHostSyncData>(reader.ReadToEnd())!;
        var host = JObject.Parse("""
            {"playerData":{
              "version":"1.1.33404","RevisionBreak":32850,"defeatedBayGull":true,"defeatedBlueAngel":false,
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
        var running = CoopHostSync.Merge(host, guest, rules, out _, "1.0.30000", 28104)!["playerData"]!;
        if ((string?) running["version"] != "1.0.30000" || (int?) running["RevisionBreak"] != 28104) {
            throw new Exception("The build target replaced the running game's save version.");
        }
        if ((string?) data["version"] != GameVersion.BuiltFor || (string?) host["playerData"]!["version"] != GameVersion.BuiltFor) {
            throw new Exception("The fallback save version and reference must match the current game build.");
        }

        if ((int?) data["RevisionBreak"] != 32850 ||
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
        CheckPermanentProgress(rules);
        CheckUpgradeSources(rules);
        CheckPouchAlternatives(rules);
        CheckPrison(rules);
        CheckFleaCaravan(rules);
        CheckFleaFestival(rules);
        CheckNpcProgress(rules);
        CheckNuuJournal(rules);
        Console.WriteLine("Bay and permanent host save sync passed.");
    }

    private static void CheckNuuJournal(CoopHostSyncData rules) {
        var host = JObject.Parse("""{"playerData":{"hasJournal":false,"QuestCompletionData":{"savedData":[]}}}""");
        var guest = JObject.Parse("""
            {"playerData":{"hasJournal":true,"QuestCompletionData":{"savedData":[
              {"Name":"Journal","Data":{"IsAccepted":true,"IsCompleted":true}}]}}}
            """);
        var joined = CoopHostSync.Merge(host, guest, rules, out _)!["playerData"]!;
        var journal = joined["QuestCompletionData"]!["savedData"]!.SingleOrDefault()?["Data"];
        if ((bool?) joined["hasJournal"] != true || journal != null) {
            throw new Exception("Joining must keep the personal journal without accepting the host's missing wish.");
        }

        var choice = new FsmState("Convo Choice");
        var repeat = new FsmState("Journal Repeat");
        var dialogue = new Fsm {
            Name = "Dialogue", ActiveState = new FsmState("Has Journal?"), States = [choice, repeat]
        };
        FsmState Next(bool accepted, bool completed, string scene = "Halfway_01",
            string path = "_NPCs/Hunter Fan Control/Nuu") =>
            Session.JournalDialogueState(dialogue, choice, scene, path, accepted, completed);

        if (Next((bool?) journal?["IsAccepted"] == true, (bool?) journal?["IsCompleted"] == true) != repeat) {
            throw new Exception("Nuu left a returning guest at Convo Choice with no tracked Journal wish and no exit.");
        }
        if (Next(true, false) != choice || Next(false, true) != choice || Next(true, true) != choice ||
            Next(false, false, "Greymoor_03") != choice || Next(false, false, path: "Other/Nuu") != choice) {
            throw new Exception("Nuu offered the journal again or another conversation was redirected.");
        }
        dialogue.ActiveState = new FsmState("Talk Journal Declined");
        if (Next(false, false) != choice) throw new Exception("A different dialogue transition was intercepted.");
        dialogue.ActiveState = new FsmState("Has Journal?");
        dialogue.States = [choice];
        if (Next(false, false) != choice) throw new Exception("Missing journal branch should preserve the original state.");
    }

    private static void CheckNpcProgress(CoopHostSyncData rules) {
        var maps = "MossGrotto Boneforest Docks Wilds Crawl HuntersNest Greymoor Bellhart Shellwood JudgeSteps Dustpens Peak Coral Swamp"
            .Split(' ').Select(area => $"Has{area}Map").ToArray();
        var fresh = new JObject {
            ["MapperLeftBoneForest"] = false, ["ShakraFinalQuestAppear"] = false, ["MapperLeftBonetown"] = false,
            ["MapperLeftPeak"] = true, ["antMerchantKilled"] = false, ["shermaPos"] = 0
        };
        var old = new JObject {
            ["MapperLeftBoneForest"] = true, ["ShakraFinalQuestAppear"] = true, ["MapperLeftBonetown"] = true,
            ["HasMelodyArchitect"] = true, ["HasMelodyConductor"] = true, ["hasHarpoonDash"] = true,
            ["seenBellBeast"] = true, ["scenesVisited"] = new JArray("Belltown"), ["shermaPos"] = 2,
            ["antMerchantKilled"] = true
        };
        foreach (var map in maps) old[map] = true;
        var merged = CoopHostSync.Merge(new JObject { ["playerData"] = fresh }, new JObject { ["playerData"] = old },
            rules, out _)!["playerData"]!;
        if (fresh.Properties().Any(p => !JToken.DeepEquals(p.Value, merged[p.Name])) ||
            !maps.All(map => (bool?) merged[map] == true) || (bool?) merged["HasMelodyArchitect"] != true ||
            (bool?) merged["HasMelodyConductor"] != true || (bool?) merged["hasHarpoonDash"] != true) {
            throw new Exception("Joining must preserve the guest's maps, melodies and skills with the host's NPCs.");
        }

        var guest = new Session(1);
        var host = new Session(0);
        guest.Connect(host);
        host.Connect(guest);
        guest.Story.MapperLeftPeak = (bool) merged["MapperLeftPeak"]!;
        guest.Story.grindleInSong_08 = true;
        void Rest(Session.PlayerData data) {
            if (!data.ShakraFinalQuestAppear && maps.All(map => (bool?) merged[map] == true) &&
                (bool?) merged["HasMelodyArchitect"] == true && (bool?) merged["HasMelodyConductor"] == true) {
                data.ShakraFinalQuestAppear = data.MapperLeftBoneForest = data.MapperLeftBonetown = data.MapperLeftPeak = true;
            }
            if ((bool?) merged["hasHarpoonDash"] == true) data.antMerchantKilled = data.ant21_ExtraBattleAdded = true;
            if ((bool?) merged["seenBellBeast"] == true && merged["scenesVisited"]!.Values<string>().Contains("Belltown")) {
                data.shermaPos = 2;
            }
            data.garmondFinalQuestReady = data.pinstressStoppedResting = data.BallowLeftSauna = true;
            data.cityMerchantInLibrary03Left = data.savedGrindleInCitadel = true;
            data.grindleInSong_08 = false;
            data.grindleChestLocation = 3;
            data.enclaveLevel = 1;
            data.SethNpcLocation = Session.PlayerData.Location.Moved;
            data.ArchitectLeft = true;
            data.geo++;
        }

        guest.PassTime(Rest);
        var story = guest.Story;
        if (story.ShakraFinalQuestAppear || story.MapperLeftBoneForest || story.MapperLeftBonetown || !story.MapperLeftPeak) {
            throw new Exception("Resting after joining with all maps and two melodies moved Shakra out of Bone_04.");
        }
        if (story.antMerchantKilled || story.ant21_ExtraBattleAdded || story.shermaPos != 0 || story.garmondFinalQuestReady ||
            story.pinstressStoppedResting || story.BallowLeftSauna || story.cityMerchantInLibrary03Left ||
            story.savedGrindleInCitadel || !story.grindleInSong_08 || story.grindleChestLocation != 0 ||
            story.enclaveLevel != 0 || story.SethNpcLocation != Session.PlayerData.Location.Start ||
            story.ArchitectLeft || story.geo != 1) {
            throw new Exception("A guest's rest advanced the host's NPCs or suppressed unrelated changes.");
        }

        host.PassTime(Rest);
        if (!host.Story.ShakraFinalQuestAppear || !host.Story.MapperLeftBoneForest || !host.Story.antMerchantKilled ||
            host.Story.shermaPos != 2 || host.Story.geo != 1) throw new Exception("Host time stopped advancing NPCs.");
        story.savedGrindleInCitadel = true;
        story.shermaPos = 1;
        story.Ready = true;
        guest.PassTime(Rest);
        if (!story.savedGrindleInCitadel || story.shermaPos != 1 || !story.ArchitectLeft || story.geo != 2) {
            throw new Exception("Resting erased an interaction or a received NPC update.");
        }
        var failure = new InvalidOperationException("Interrupted rest");
        try {
            guest.PassTime(data => {
                data.MapperLeftBoneForest = true;
                throw failure;
            });
            throw new Exception("Interrupted rest did not propagate its failure.");
        } catch (InvalidOperationException e) when (e == failure) {
            if (story.MapperLeftBoneForest) throw new Exception("Interrupted rest left Shakra missing.");
        }
        guest.LoseConnection();
        guest.PassTime(Rest);
        if (!story.MapperLeftBoneForest || story.shermaPos != 2) throw new Exception("Offline NPCs stayed frozen.");
    }

    private static void CheckFleaCaravan(CoopHostSyncData rules) {
        var host = JObject.Parse("""
            {"playerData":{"CaravanTroupeLocation":1,"QuestCompletionData":{"savedData":[
              {"Name":"Save the Fleas Pre","Data":{"IsAccepted":true,"IsCompleted":false,
                "WasEverCompleted":false,"CompletedCount":0,"HasBeenSeen":false}},
              {"Name":"Save the Fleas","Data":{"IsAccepted":false,"IsCompleted":false}}
            ]}}}
            """);
        var guest = JObject.Parse("""
            {"playerData":{"QuestCompletionData":{"savedData":[
              {"Name":"Save the Fleas Pre","Data":{"IsAccepted":true,"HasBeenSeen":true}}
            ]}}}
            """);
        var world = host["playerData"]!;
        var wishes = world["QuestCompletionData"]!["savedData"]!;
        var pre = wishes[0]!["Data"]!;
        foreach (var location in new[] { 1, 2, 3 }) {
            world["CaravanTroupeLocation"] = location;
            var result = CoopHostSync.Merge(host, guest, rules, out var report)!;
            var data = result["playerData"]!;
            var log = data["QuestCompletionData"]!["savedData"]!;
            var state = log[0]!["Data"]!;
            if ((bool?) state["IsCompleted"] != true || (bool?) state["WasEverCompleted"] != true ||
                (bool?) state["IsAccepted"] != true || (bool?) state["HasBeenSeen"] != true ||
                (int?) state["CompletedCount"] != 0 || !JToken.DeepEquals(log[1], wishes[1]) ||
                (bool?) pre["IsCompleted"] != false || report.Rewards != 0) {
                throw new Exception($"Caravan location {location} did not close only the pending leader wish.");
            }

            if (!JToken.DeepEquals(result, CoopHostSync.Merge(host, result, rules, out var again)) ||
                again.Wishes != 0 || again.Rewards != 0) {
                throw new Exception("Rejoining repeated a caravan wish change or reward.");
            }

            guest = result;
        }

        foreach (var (location, accepted) in new[] { (0, true), (1, false), (-1, true), (99, true) }) {
            world["CaravanTroupeLocation"] = location;
            pre["IsAccepted"] = accepted;
            var result = CoopHostSync.Merge(host, guest, rules, out _)!;
            var state = result["playerData"]!["QuestCompletionData"]!["savedData"]![0]!["Data"]!;
            if ((bool?) state["IsCompleted"] != false || (bool?) state["WasEverCompleted"] != false ||
                (bool?) state["IsAccepted"] != accepted) {
                throw new Exception("A rollback, unknown location or unaccepted leader wish granted progress.");
            }
        }

        world["CaravanTroupeLocation"] = 1;
        pre["IsCompleted"] = true;
        pre["WasEverCompleted"] = true;
        pre["CompletedCount"] = 1;
        var done = CoopHostSync.Merge(host, host, rules, out _)!;
        if (!JToken.DeepEquals(wishes, done["playerData"]!["QuestCompletionData"]!["savedData"])) {
            throw new Exception("Travel changed an already completed leader wish.");
        }

        wishes[0]!.Remove();
        var skipped = CoopHostSync.Merge(host, guest, rules, out _)!;
        if (!JToken.DeepEquals(wishes, skipped["playerData"]!["QuestCompletionData"]!["savedData"])) {
            throw new Exception("Travel added a skipped leader wish.");
        }
    }

    private static void CheckFleaFestival(CoopHostSyncData rules) {
        var host = JObject.Parse("""
            {"playerData":{"FleaGamesCanStart":true,"FleaGamesStarted":true,"FleaGamesEnded":false,
              "QuestCompletionData":{"savedData":[
                {"Name":"Flea Games Pre","Data":{"IsAccepted":true,"IsCompleted":false,"CompletedCount":0}}
              ]}}}
            """);
        var guest = JObject.Parse("""
            {"playerData":{"QuestCompletionData":{"savedData":[
              {"Name":"Flea Games Pre","Data":{"IsAccepted":true,"HasBeenSeen":true}}
            ]}}}
            """);
        static JArray Wishes(JObject save) => (JArray) save["playerData"]!["QuestCompletionData"]!["savedData"]!;
        static JToken? State(JObject save, string name) =>
            Wishes(save).SingleOrDefault(entry => (string?) entry["Name"] == name)?["Data"];

        var original = host.DeepClone();
        var joined = CoopHostSync.Merge(host, guest, rules, out var report)!;
        var pre = State(joined, "Flea Games Pre");
        var games = State(joined, "Flea Games");
        if ((bool?) pre?["IsCompleted"] != true || (bool?) pre?["WasEverCompleted"] != true ||
            (bool?) pre?["HasBeenSeen"] != true || (int?) pre?["CompletedCount"] != 0 ||
            (bool?) games?["IsAccepted"] != true || (bool?) games?["IsCompleted"] == true ||
            (bool?) games?["WasEverCompleted"] == true || report.Rewards != 0 || !JToken.DeepEquals(original, host)) {
            throw new Exception($"Festival started but the leader's wish did not advance: {Wishes(joined)}");
        }

        if (!JToken.DeepEquals(joined, CoopHostSync.Merge(host, joined, rules, out var again)) ||
            again.Wishes != 0 || again.Rewards != 0) {
            throw new Exception("Rejoining repeated a festival wish change or reward.");
        }

        var world = host["playerData"]!;
        world["FleaGamesStarted"] = false;
        var before = CoopHostSync.Merge(host, joined, rules, out _)!;
        if ((bool?) State(before, "Flea Games Pre")?["IsCompleted"] != false || State(before, "Flea Games") != null) {
            throw new Exception("Rolling back to the invitation skipped the festival introduction.");
        }

        world["FleaGamesStarted"] = true;
        var invitation = State(host, "Flea Games Pre")!;
        invitation["IsAccepted"] = false;
        var skipped = CoopHostSync.Merge(host, joined, rules, out _)!;
        if ((bool?) State(skipped, "Flea Games Pre")?["IsCompleted"] != false || State(skipped, "Flea Games") != null) {
            throw new Exception("A skipped invitation granted festival progress.");
        }

        invitation["IsAccepted"] = true;
        invitation["IsCompleted"] = true;
        invitation["WasEverCompleted"] = true;
        Wishes(host).Add(JObject.Parse("""{"Name":"Flea Games","Data":{"IsAccepted":false,"CompletedCount":0}}"""));
        var pending = CoopHostSync.Merge(host, guest, rules, out _)!;
        if ((bool?) State(pending, "Flea Games")?["IsAccepted"] != true) {
            throw new Exception("The inactive festival wish was not accepted after the introduction.");
        }

        invitation["IsCompleted"] = false;
        invitation["WasEverCompleted"] = false;
        var main = State(host, "Flea Games")!;
        main["IsAccepted"] = true;
        State(joined, "Flea Games")!["HasBeenSeen"] = true;
        var active = CoopHostSync.Merge(host, joined, rules, out _)!;
        if ((bool?) State(active, "Flea Games Pre")?["IsCompleted"] != true ||
            (bool?) State(active, "Flea Games")?["HasBeenSeen"] != true) {
            throw new Exception("A synced festival wish left the invitation open or reset the player's read state.");
        }

        main["IsCompleted"] = true;
        main["WasEverCompleted"] = true;
        main["CompletedCount"] = 1;
        var done = CoopHostSync.Merge(host, guest, rules, out var completed)!;
        if (!JToken.DeepEquals(main, State(done, "Flea Games")) || completed.Rewards != 0 ||
            (bool?) State(done, "Flea Games Pre")?["IsCompleted"] != true) {
            throw new Exception("Closing the leader's wish changed the completed festival.");
        }

        world["FleaGamesEnded"] = true;
        Wishes(host).Last!.Remove();
        var ended = CoopHostSync.Merge(host, joined, rules, out _)!;
        if (State(ended, "Flea Games") != null || (bool?) State(ended, "Flea Games Pre")?["IsCompleted"] != true) {
            throw new Exception("An ended festival left a pending invitation or reopened the games.");
        }
    }

    private static int Amount(JToken data, string name) =>
        (int?) data["Collectables"]?["savedData"]?.SingleOrDefault(entry => (string?) entry["Name"] == name)?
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
            !tools.SetEquals(["Deep Pearl", "Salt Satchel", "Treasure Tracker"]) || Amount(data, "Bay Island Lab Key") != 0 ||
            !JToken.DeepEquals(merged, CoopHostSync.Merge(host, merged, rules, out _))) {
            throw new Exception("Missing or repeated Bay wish reward, equipment or spent key.");
        }

        if ((bool?) quests["Bay Linecaster"]["HasBeenSeen"] != true ||
            (bool?) quests["Bay Gull Eggs"]["HasBeenSeen"] != false ||
            (bool?) quests["Courier Delivery Bay"]["IsAccepted"] != true ||
            (bool?) data["PurchasedBayTreasureTracker"] != true || (int?) data["LinecasterToolState"] != 1 ||
            (bool?) data["HasLocketLure"] != true || (bool?) data["hasLavaLure"] != true ||
            Amount(data, "Reelbug Kite") != 1 || data["ReelbugsDeposited"] != null) {
            throw new Exception("Incorrect Bay journal, courier, tool purchase or personal catch state.");
        }
    }

    private static void CheckPermanentProgress(CoopHostSyncData rules) {
        var host = JObject.Parse("""
            {"playerData":{
              "geo":123,"completionPercentage":100,"hasQuill":true,"QuillState":1,"hasPinShop":true,
              "hasMarker_d":true,"scenesVisited":["Town","Lake","Lake"],"scenesMapped":["Lake"],
              "scenesEncounteredBench":["Town"],"placedMarkers":[1],"nailUpgrades":4,"ToolPouchUpgrades":4,
              "ToolKitUpgrades":4,"silkMax":18,"silkSpoolParts":0,"maxHealthBase":10,"heartPieces":0,
              "Tools":{"savedData":[{"Name":"Ladybug Straight Pin","Data":{"IsUnlocked":true}},
                {"Name":"Unknown","Data":{"IsUnlocked":true}},{"Name":"Longneedle","Data":{"IsUnlocked":false}},
                {"Name":"Dazzle Bind","Data":{"IsUnlocked":true,"IsHidden":true}},
                {"Name":"WebShot Forge","Data":{"IsUnlocked":true}},
                {"Name":"Tack","Data":{"IsUnlocked":true,"AmountLeft":9}}]}
            }}
            """);
        var maps = "MossGrotto Wilds Boneforest Docks Greymoor Bellhart Shellwood Crawl HuntersNest JudgeSteps " +
                   "Dustpens Peak Coral Swamp";
        var fields = maps.Split(' ').Select(area => $"Has{area}Map").ToList();
        foreach (var field in fields) {
            host["playerData"]![field] = true;
        }

        string[] purchases = ["Compass", "Rosary Magnet", "Sting Shard", "Lava Charm", "Multibind", "Thief Claw",
            "Thief Charm", "Wallcling", "Musician Charm", "Spool Extender", "Cogwork Saw", "Brolly Spike", "Scuttlebrace"];
        foreach (var name in purchases) {
            ((JArray) host["playerData"]!["Tools"]!["savedData"]!).Add(new JObject {
                ["Name"] = name, ["Data"] = new JObject { ["IsUnlocked"] = true, ["AmountLeft"] = 7 }
            });
        }

        var guest = JObject.Parse("""
            {"playerData":{
              "geo":42,"completionPercentage":74,"hasQuill":false,"QuillState":3,"HasAbyssMap":true,
              "scenesVisited":["Mine","Town"],"scenesMapped":["Mine"],"placedMarkers":[2],
              "nailUpgrades":0,"ToolPouchUpgrades":1,"ToolKitUpgrades":1,"maxHealthBase":9,"maxHealth":8,
              "heartPieces":2,"silkMax":16,"silkSpoolParts":0,"CurrentCrestID":"Hunter",
              "Tools":{"savedData":[{"Name":"Tack","Data":{"IsUnlocked":true,"AmountLeft":2}},
                {"Name":"WebShot Weaver","Data":{"IsUnlocked":true}}]}
            }}
            """);
        var originalHost = host.DeepClone();
        var originalGuest = guest.DeepClone();
        foreach (var input in new[] { guest, JObject.Parse("""{"playerData":{}}""") }) {
            var merged = CoopHostSync.Merge(host, input, rules, out var report)!;
            var data = merged["playerData"]!;
            var tools = data["Tools"]!["savedData"]!.ToDictionary(t => (string) t["Name"]!, t => t["Data"]!);
            var empty = input != guest;
            if (fields.Any(field => (bool?) data[field] != true) || (bool?) data["hasQuill"] != true ||
                (bool?) data["hasPinShop"] != true || (bool?) data["hasMarker_d"] != true ||
                (string?) data["scenesEncounteredBench"]!.Single() != "Town" ||
                !data["scenesVisited"]!.Values<string>().SequenceEqual(empty ? ["Town", "Lake"] : ["Mine", "Town", "Lake"]) ||
                !data["scenesMapped"]!.Values<string>().SequenceEqual(empty ? ["Lake"] : ["Mine", "Lake"])) {
                throw new Exception("Missing maps, quill, pin or unique scene history.");
            }

            if (purchases.Any(name => (bool?) tools[name]["IsUnlocked"] != true) || tools.Count != purchases.Length + 2 ||
                !tools.ContainsKey(empty ? "WebShot Forge" : "WebShot Weaver") || (int?) tools["Compass"]["AmountLeft"] != 0 ||
                (int?) tools["Tack"]["AmountLeft"] != (empty ? 0 : 2) ||
                (int?) data["nailUpgrades"] != 4 || (int?) data["ToolPouchUpgrades"] != 4 ||
                (int?) data["ToolKitUpgrades"] != 4 || (int?) data["maxHealthBase"] != 10 ||
                (int?) data["maxHealth"] != (empty ? 10 : 9) || (int?) data["silkMax"] != 18 ||
                (int?) data["heartPieces"] != 0 || (int?) data["silkSpoolParts"] != 0 ||
                report.Shards != (empty ? 20 : 2) || report.Spools != (empty ? 18 : 4)) {
                throw new Exception("Incorrect permanent tools, personal charges or upgrade totals.");
            }

            foreach (var field in new[] { "geo", "completionPercentage", "placedMarkers", "CurrentCrestID" }) {
                if (!JToken.DeepEquals(data[field], input["playerData"]![field])) {
                    throw new Exception($"Overwrote personal field {field}.");
                }
            }

            if ((!empty && ((int?) data["QuillState"] != 3 || (bool?) data["HasAbyssMap"] != true)) ||
                !JToken.DeepEquals(merged, CoopHostSync.Merge(host, merged, rules, out _)) ||
                !JToken.DeepEquals(host, originalHost) || !JToken.DeepEquals(guest, originalGuest)) {
                throw new Exception("Joining lost local progress, mutated input or changed on retry.");
            }
        }
    }

    private static void CheckUpgradeSources(CoopHostSyncData rules) {
        var host = JObject.Parse("""
            {"playerData":{"nailUpgrades":1,"ToolKitUpgrades":2,"ToolPouchUpgrades":1,"PurchasedForgeToolKit":true,
              "PurchasedPilgrimsRestToolPouch":true,"PurchasedBonebottomHeartPiece":true,"maxHealthBase":5,
              "heartPieces":3,"silkMax":10,"MetCaravanTroupeLeaderJudge":true,"MerchantEnclaveSpoolPiece":true,
              "QuestCompletionData":{"savedData":[{"Name":"Crow Feathers","Data":{"IsCompleted":true}},
                {"Name":"Ant Trapper","Data":{"IsCompleted":true}}]}},
             "sceneData":{"persistentBools":{"serializedList":[{"SceneName":"Dock_08","ID":"Heart Piece","Value":true}]}}}
            """);
        var guest = JObject.Parse("""
            {"playerData":{"nailUpgrades":3,"ToolKitUpgrades":1,"ToolPouchUpgrades":1,"PurchasedArchitectToolKit":true,
              "PurchasedBelltownToolPouch":true,"MerchantEnclaveShellFragment":true,"maxHealthBase":5,"maxHealth":5,
              "heartPieces":1,"silkMax":9,"silkSpoolParts":1,"PurchasedBelltownSpoolSegment":true}}
            """);
        var merged = CoopHostSync.Merge(host, guest, rules, out _)!;
        var data = merged["playerData"]!;
        if ((int?) data["ToolPouchUpgrades"] != 2 || (int?) data["ToolKitUpgrades"] != 3 ||
            (int?) data["nailUpgrades"] != 3 || (int?) data["maxHealthBase"] != 6 || (int?) data["heartPieces"] != 0 ||
            (int?) data["silkMax"] != 10 || (int?) data["silkSpoolParts"] != 1 ||
            (bool?) data["PurchasedForgeToolKit"] != true || (bool?) data["PurchasedArchitectToolKit"] != true ||
            (bool?) data["MerchantEnclaveSpoolPiece"] != true || (bool?) data["PurchasedBonebottomHeartPiece"] != true) {
            throw new Exception("Distinct upgrade purchases, pickups or wishes were lost or counted twice.");
        }

        var earlier = CoopHostSync.Merge(guest, merged, rules, out _)!;
        if (!JToken.DeepEquals(merged, CoopHostSync.Merge(host, earlier, rules, out _))) {
            throw new Exception("Rejoining after a host change duplicated an upgrade.");
        }
    }

    private static void CheckPouchAlternatives(CoopHostSyncData rules) {
        var host = JObject.Parse("""
            {"playerData":{"pinGalleriesCompleted":1,"ToolPouchUpgrades":1,
              "Tools":{"savedData":[{"Name":"WebShot Architect","Data":{"IsUnlocked":true}}]}}}
            """);
        var guest = JObject.Parse("""
            {"playerData":{"pinGalleriesCompleted":0,"PurchasedBelltownToolPouch":true,"ToolPouchUpgrades":1}}
            """);
        var first = CoopHostSync.Merge(host, guest, rules, out _)!;
        host["sceneData"] = JObject.Parse("""
            {"persistentBools":{"serializedList":[
             {"SceneName":"Bone_12","ID":"Ladybug Craft Pickup","Value":true},
             {"SceneName":"Shadow_Weavehome","ID":"Collectable Item Pickup","Value":true}]}}
            """);
        var second = CoopHostSync.Merge(host, first, rules, out _)!;
        if ((int?) first["playerData"]!["ToolPouchUpgrades"] != 2 ||
            (int?) second["playerData"]!["ToolPouchUpgrades"] != 2 ||
            (int?) second["playerData"]!["pinGalleriesCompleted"] != 0 ||
            Amount(second["playerData"]!, "Broken SilkShot") != 0 ||
            !JToken.DeepEquals(second, CoopHostSync.Merge(host, second, rules, out _))) {
            throw new Exception("Repeated an alternate pouch reward or restored a spent Silkshot component.");
        }
    }

    private static void CheckPrison(CoopHostSyncData rules) {
        var failures = new List<string>();

        void Check(string name, string hostCrest, bool won, JObject guest, string crest, int geo, int storedGeo) {
            var host = new JObject {
                ["playerData"] = new JObject {
                    ["CurrentCrestID"] = hostCrest, ["slab_cloak_battle_completed"] = won, ["respawnScene"] = "Host_Room",
                    ["geo"] = 999, ["TempGeoStore"] = 888,
                    ["ToolEquips"] = JObject.Parse("""
                        {"savedData":[{"Name":"Hunter_v2","Data":{"IsUnlocked":true}}]}
                        """)
                }
            };
            var original = guest.DeepClone();
            var merged = CoopHostSync.Merge(host, new JObject { ["playerData"] = guest }, rules, out _)!;
            var data = merged["playerData"]!;
            if ((string?) data["CurrentCrestID"] != crest || (int?) data["geo"] != geo ||
                (int?) data["TempGeoStore"] != storedGeo || (int?) data["ShellShards"] != geo * 2 ||
                (int?) data["TempShellShardStore"] != storedGeo * 2 || (string?) data["respawnScene"] != "Host_Room" ||
                !JToken.DeepEquals(original, guest) ||
                !JToken.DeepEquals(merged, CoopHostSync.Merge(host, merged, rules, out _))) {
                failures.Add($"{name}: {data["CurrentCrestID"]}, {data["geo"]}, {data["TempGeoStore"]}");
            }
        }

        JObject Guest(string crest, string? previous, int geo, int storedGeo) => new() {
            ["CurrentCrestID"] = crest, ["PreviousCrestID"] = previous, ["slab_cloak_battle_completed"] = false,
            ["geo"] = geo, ["TempGeoStore"] = storedGeo, ["ShellShards"] = geo * 2, ["TempShellShardStore"] = storedGeo * 2
        };

        Check("both imprisoned", "Cloakless", false, Guest("Cloakless", "Reaper", 5, 100), "Cloakless", 5, 100);
        Check("host never caught", "Reaper", false, Guest("Cloakless", "Reaper", 5, 100), "Reaper", 105, 0);
        Check("host already escaped", "Reaper", true, Guest("Cloakless", "Reaper", 5, 100), "Reaper", 105, 0);
        Check("only the host imprisoned", "Cloakless", false, Guest("Reaper", "", 5, 0), "Reaper", 5, 0);
        Check("crest replaced by the host's version", "Reaper", false, Guest("Cloakless", "Hunter", 5, 100), "Hunter_v2", 105, 0);
        Check("no crest to go back to", "Reaper", false, Guest("Cloakless", null, 5, 100), "Hunter_v2", 105, 0);
        Check("clothes back without the money", "Reaper", true, Guest("Reaper", "Reaper", 5, 100), "Reaper", 105, 0);

        if (failures.Count > 0) {
            throw new Exception("The prison state did not follow the host: " + string.Join("; ", failures));
        }
    }
}
