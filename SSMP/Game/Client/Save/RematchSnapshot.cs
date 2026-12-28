using Newtonsoft.Json.Linq;

namespace SSMP.Game.Client.Save;

internal static class RematchSnapshot {
    internal static JObject Capture(global::GameManager game) {
        var data = new SaveGameData(game.playerData, game.sceneData);
        var snapshot = JObject.Parse(SaveDataUtility.SerializeSaveData(data, null));
        if (snapshot["playerData"] is not JObject player || snapshot["sceneData"] is not JObject) {
            throw new System.IO.InvalidDataException("The adventure snapshot is incomplete.");
        }
        player["playTime"] = System.Math.Max((float?) player["playTime"] ?? 0f, game.PlayTime);
        return snapshot;
    }
}
