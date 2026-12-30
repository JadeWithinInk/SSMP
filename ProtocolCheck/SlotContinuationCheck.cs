extern alias production;

using Newtonsoft.Json.Linq;
using SSMP.Game.Client.Save;
using CoopHostSync = production::SSMP.Game.Client.Save.CoopHostSync;
using CoopHostSyncData = production::SSMP.Game.Client.Save.CoopHostSyncData;

namespace ProtocolCheck;

internal static class SlotContinuationCheck {
    public static void Run() {
        JObject Game(int money) => new() {
            ["playerData"] = new JObject { ["permadeathMode"] = 0, ["health"] = 5, ["geo"] = money },
            ["sceneData"] = new JObject()
        };
        const string scene = "Boss_Entrance";
        var host = Game(10);
        var guest = Game(50);
        byte[] Capture(string key, int slot, float x, string gate, JObject game) => QuickSaveTransfer.Pack(new JObject {
            ["Version"] = 1, ["Player"] = key, ["Slot"] = slot, ["Scene"] = scene, ["X"] = x,
            ["Y"] = 5, ["EntryGate"] = gate, ["Game"] = game, ["Marker"] = new JObject(),
            ["Transient"] = new JObject {
                ["isInventoryOpen"] = key == "guest", ["disablePause"] = key == "host",
                ["silkParts"] = 2, ["disableInventory"] = true
            }
        }.ToString());
        var record = new QuickSaveRecord(scene, DateTime.UtcNow, new() {
            ["host"] = Capture("host", 1, 2, "left1", host), ["guest"] = Capture("guest", 3, 6, "right1", guest)
        });
        UnifiedSlotDocument.PutAnchor(host, record);
        var reopened = JObject.Parse(host.ToString());
        var anchor = SlotContinuation.ForTeam(UnifiedSlotDocument.ReadAnchor(reopened), ["guest", "host"], false);
        if (anchor?.Scene != scene || (float?) UnifiedSlotDocument.Member(anchor, "host")["X"] != 2 ||
            (float?) UnifiedSlotDocument.Member(anchor, "guest")["X"] != 6) {
            throw new Exception("Reopening the original team lost their saved positions.");
        }
        foreach (var (key, slot, gate) in new[] { ("host", 1, "left1"), ("guest", 3, "right1") }) {
            var member = UnifiedSlotDocument.Member(anchor, key);
            var transient = (JObject) member["Transient"]!;
            SlotContinuation.ClearMapState(transient);
            if ((bool?) transient["isInventoryOpen"] != false || (bool?) transient["disablePause"] != false ||
                (int?) transient["silkParts"] != 2 || (bool?) transient["disableInventory"] != true) {
                throw new Exception($"Rejoining as {key} restored a map lock or changed unrelated player state: {transient}");
            }
            var saved = (string?) member["EntryGate"];
            var entry = new SlotContinuation.AnchorEntry(slot, key, scene, 41, saved);
            if (!entry.ContainsDoor(scene, []) || !entry.ContainsDoor(scene + "_sub", ["_sub"]) ||
                entry.ContainsDoor("OtherRoom", ["_sub"]) || entry.ContainsDoor(scene + "_other", ["_sub"])) {
                throw new Exception("A missing checkpoint door must not redirect a disconnect to another loaded room.");
            }
            string? Resolve(SlotContinuation.AnchorEntry? placed, string actual = "dreamGate") =>
                SlotContinuation.EntryGate(actual, placed, slot, key, scene, 41);
            if (Resolve(entry) != gate || Resolve(entry with { Gate = Resolve(entry) }) != gate ||
                Resolve(entry, "top1") != "top1" || Resolve(null) != null ||
                Resolve(entry with { Room = 40 }) != null || Resolve(entry with { Scene = "Bay_Cave_Sub" }) != null ||
                Resolve(entry with { Slot = slot + 1 }) != null || Resolve(entry with { Player = "other" }) != null ||
                Resolve(entry with { Gate = null }) != null || Resolve(entry with { Gate = "" }) != null ||
                Resolve(entry with { Gate = "dreamGate" }) != null) {
                throw new Exception("Only the current player's actual anchor arrival can recover a real checkpoint door.");
            }
        }
        var closed = new JObject { ["isInventoryOpen"] = false, ["disablePause"] = false };
        var unchanged = closed.DeepClone();
        SlotContinuation.ClearMapState(closed);
        if (!JToken.DeepEquals(closed, unchanged)) throw new Exception("A closed map changed on rejoin.");
        var incomplete = new JObject { ["silkParts"] = 2 };
        SlotContinuation.ClearMapState(incomplete);
        if (incomplete.Count != 1) throw new Exception("Missing transient fields were silently supplied.");

        var captured = (JObject) UnifiedSlotDocument.Member(anchor, "guest")["Game"]!;
        var latest = Game(80);
        JObject? Pick(int slot, string key, bool coOp, JObject? native, JObject? stamped = null) =>
            SlotContinuation.MemberProgress(slot, 3, key, "guest", coOp, native, captured, stamped);
        if (!JToken.DeepEquals(Pick(3, "guest", true, guest), guest) || Pick(3, "guest", true, latest, latest) != latest ||
            Pick(1, "guest", true, guest) != null || Pick(3, "other", true, guest) != null ||
            Pick(3, "guest", false, guest) != null) {
            throw new Exception("The selected player's slot and generation must match the stored continuation.");
        }
        if (Pick(3, "guest", true, null, latest) != null) {
            throw new Exception("An unreadable existing slot was replaced by cached progress.");
        }
        var death = Game(7);
        var fallen = (JObject) death["playerData"]!;
        fallen["health"] = 0;
        fallen["maxHealth"] = 10;
        fallen["respawnScene"] = "Bay_Cave_Sub";
        fallen["respawnMarkerName"] = "RestBench";
        var waking = Pick(3, "guest", true, death, death);
        if (waking == null || !SlotContinuation.CanRespawn(waking, JToken.DeepEquals(waking, captured), false) ||
            (int?) waking["playerData"]?["geo"] != 7 || (int?) fallen["health"] != 0) {
            throw new Exception("A native death save must allow respawn and keep the latest personal progress.");
        }
        if (Pick(3, "guest", true, death) != captured || SlotContinuation.CanRespawn(death, true, false) ||
            SlotContinuation.CanRespawn(death, false, true)) {
            throw new Exception("A captured snapshot or a Steel Soul decision allowed native respawn.");
        }
        foreach (var (field, value) in new (string, JToken?)[] {
            ("permadeathMode", 1), ("permadeathMode", 2), ("permadeathMode", null),
            ("health", -1), ("health", 3), ("health", null), ("health", "0"),
            ("maxHealth", 0), ("maxHealth", null), ("respawnScene", ""), ("respawnMarkerName", null)
        }) {
            var invalid = (JObject) death.DeepClone();
            var player = (JObject) invalid["playerData"]!;
            if (value == null) player.Remove(field);
            else player[field] = value;
            if (SlotContinuation.CanRespawn(invalid, false, false)) {
                throw new Exception($"Unexpected native respawn with {field}={value}.");
            }
        }
        var ended = Game(50);
        ended["playerData"]!["permadeathMode"] = 2;
        if (Pick(3, "guest", true, ended) != null || SlotContinuation.ForTeam(anchor, ["host", "other"], false) != null) {
            throw new Exception("An unrelated or ended slot was accepted.");
        }
        latest["playerData"]!["permadeathMode"] = 1;
        if (Pick(3, "guest", true, latest) != null) {
            throw new Exception("An existing slot switched modes to continue.");
        }
        var generation = anchor.SavedUtc.Ticks;
        JObject? Recover(int slot = 3, string key = "guest", string sender = "host", bool authoritative = true,
            long? stamp = null, JObject? snapshot = null) =>
            SlotContinuation.RecoverEmptySlot(slot, 3, key, "guest", stamp ?? generation,
                authoritative, sender, ["host"], snapshot ?? captured);
        var recovered = Recover();
        if (recovered != captured || Recover(slot: 1) != null || Recover(key: "other") != null ||
            Recover(sender: "other") != null || Recover(authoritative: false) != null ||
            Recover(stamp: 0) != null || Recover(stamp: DateTime.MaxValue.Ticks + 1) != null ||
            Recover(snapshot: ended) != null || Recover(snapshot: new JObject()) != null) {
            throw new Exception("Empty-slot recovery must use the original member, slot, host and valid checkpoint.");
        }

        host["playerData"]!["respawnScene"] = "Host_Bench";
        host["playerData"]!["permadeathMode"] = 1;
        var rules = new CoopHostSyncData { Fields = new() { ["host"] = ["respawnScene"] } };
        var merged = CoopHostSync.Merge(host, recovered!, rules, out _, "test", 0);
        if ((int?) merged?["playerData"]?["geo"] != 50 ||
            (int?) merged["playerData"]?["permadeathMode"] != 0 ||
            (string?) merged["playerData"]?["respawnScene"] != "Host_Bench") {
            throw new Exception("Recovery lost personal progress or failed to align host progress.");
        }
        CheckEmptySlotWrites(merged, generation, Game(0));

        reopened[UnifiedSlotDocument.Key] = UnifiedSlotDocument.Stamp(0);
        if (SlotContinuation.ForTeam(UnifiedSlotDocument.ReadAnchor(reopened), ["host", "guest"], false) != null) {
            throw new Exception("Sitting at a bench must use the native continue position.");
        }
        Console.WriteLine("Slot continuation passed: saved positions, personal progress, slot and host identity, empty-slot writes and failures.");
    }

    private static void CheckEmptySlotWrites(JObject recovered, long generation, JObject newGuest) {
        var folder = Directory.CreateTempSubdirectory();
        try {
            var primary = Path.Combine(folder.FullName, "slot.dat");
            var backup = Path.Combine(folder.FullName, "slot.dat.bak");
            bool Missing() => SlotContinuation.IsMissingFile(primary) && SlotContinuation.IsMissingFile(backup);

            var writes = 0;
            var loads = 0;
            void Attempt(Func<bool> probe, JObject game, long stamp, bool writeSucceeds) =>
                SlotContinuation.WriteEmptySlot(probe, done => {
                    writes++;
                    if (writeSucceeds) {
                        game[UnifiedSlotDocument.Key] = UnifiedSlotDocument.Stamp(stamp);
                        File.WriteAllText(primary, game.ToString());
                    }
                    done(writeSucceeds);
                }, success => {
                    if (success) loads++;
                });

            Attempt(() => throw new IOException("read failed"), recovered, generation, true);
            Attempt(() => throw new UnauthorizedAccessException("access denied"), recovered, generation, true);
            File.WriteAllText(backup, "unreadable backup");
            Attempt(Missing, recovered, generation, true);
            File.Delete(backup);
            File.WriteAllBytes(primary, []);
            Attempt(Missing, recovered, generation, true);
            if (writes != 0 || loads != 0 || new FileInfo(primary).Length != 0) {
                throw new Exception("An occupied or unreadable slot was used as an empty target.");
            }

            File.Delete(primary);
            Attempt(Missing, recovered, generation, false);
            if (writes != 1 || loads != 0 || !Missing()) {
                throw new Exception("A failed write was published or loaded.");
            }

            Attempt(Missing, recovered, generation, true);
            var stored = JObject.Parse(File.ReadAllText(primary));
            if (writes != 2 || loads != 1 || (long?) UnifiedSlotDocument.Extension(stored)?["generation"] != generation ||
                (int?) stored["playerData"]?["geo"] != 50) {
                throw new Exception("The empty slot did not publish the restored member's progress and generation.");
            }

            File.Delete(primary);
            Attempt(Missing, newGuest, 0, true);
            stored = JObject.Parse(File.ReadAllText(primary));
            if (writes != 3 || loads != 2 || (long?) UnifiedSlotDocument.Extension(stored)?["generation"] != 0 ||
                (int?) stored["playerData"]?["geo"] != 0) {
                throw new Exception("A normal new guest could not publish a fresh save.");
            }
        } finally {
            folder.Delete(recursive: true);
        }
    }
}
