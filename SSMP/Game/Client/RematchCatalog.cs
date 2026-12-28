using System;
using System.Linq;
using SSMP.Util;
using TeamCherry.Localization;
using UnityEngine.AddressableAssets;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client;

internal static class RematchCatalog {
    internal sealed record Target(string Id, string Scene, string Defeat, string Title, string English, string Chinese);

    private static readonly Target[] Targets = [
        new("bellbeast", "Bone_05", "defeatedBellBeast", "BELLBEAST", "Bell Beast", "钟兽"),
        new("lace", "Bone_East_12", "defeatedLace1", "LACE", "Lace", "蕾丝"),
        new("fourth", "Bone_East_08", "defeatedSongGolem", "SONG_GOLEM", "Fourth Chorus", "第四合唱团"),
        new("beastfly", "Ant_19", "defeatedBoneFlyerGiant", "GIANT_BONE_FLYER", "Savage Beastfly", "野兽蝇"),
        new("beastfly2", "Bone_East_08", "defeatedBoneFlyerGiantGolemScene", "GIANT_BONE_FLYER", "Savage Beastfly", "野兽蝇"),
        new("splinter", "Shellwood_18", "defeatedSplinterQueen", "SPLINTER_QUEEN", "Sister Splinter", "裂姊"),
        new("widow", "Belltown_Shrine", "spinnerDefeated", "SPINNER", "Widow", "黑寡妇"),
        new("conchflies", "Coral_11", "defeatedCoralDrillers", "DRILLERS", "Great Conchflies", "巨型螺蝇"),
        new("judge", "Coral_Judge_Arena", "defeatedLastJudge", "LAST_JUDGE", "Last Judge", "末代审判者"),
        new("phantom", "Organ_01", "defeatedPhantom", "PHANTOM", "Phantom", "幻影"),
        new("dancers", "Cog_Dancers", "defeatedCogworkDancers", "COGWORK_DANCERS", "Cogwork Dancers", "机杼舞者"),
        new("trobbio", "Library_13", "defeatedTrobbio", "TROBBIO", "Trobbio", "特罗比奥"),
        new("foremen", "Dock_09", "defeatedDockForemen", "DOCK_GUARD_DUO", "Signis & Gron", "西格尼斯与格隆"),
        new("zapnest", "Coral_29", "defeatedZapCoreEnemy", "ZAPNEST_BOSS", "Voltvyrm", "伏光虫"),
        new("palestag", "Clover_19", "defeatedWhiteCloverstag", "WHITE_CLOVERSTAG", "Palestag", "苍白鹿")
    ];

    internal static Target? Find(string id) => Array.Find(Targets, target => target.Id == id);

    internal static string SceneOf(string id) => Find(id)?.Scene ?? "";

    internal static string NameOf(string id) => Find(id) is { } target ? DisplayName(target) : "";

    private static string DisplayName(Target target) {
        var key = target.Title + "_MAIN";
        var name = Language.Has(key, "Titles") ? Language.Get(key, "Titles") : "";
        if (string.IsNullOrWhiteSpace(name) || name == key) name = Lang.Pick(target.English, target.Chinese);
        return target.Id switch {
            "beastfly" => name + Lang.Pick(" (Chapel)", "（教堂）"),
            "beastfly2" => name + Lang.Pick(" (Far Fields)", "（远野）"),
            _ => name
        };
    }

    internal static (string Id, string Name)[] Choices() {
        var cleared = Save.CoopSave.GetDefeatRecords();
        return Targets.Where(target => cleared.Contains(target.Defeat) && Available(target.Id))
            .Select(target => (target.Id, DisplayName(target))).ToArray();
    }

    internal static bool Available(string id) {
        if (Find(id) is not { } target) return false;
        try {
            return BossRoomCoop.SupportsRematch(target);
        } catch (Exception e) {
            Logger.Warn($"Could not check rematch '{id}': {e.Message}");
            return false;
        }
    }

    internal static bool HasScene(string scene) =>
        Addressables.ResourceLocators.Any(locator => locator.Locate("Scenes/" + scene, null, out _));
}
