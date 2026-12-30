using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace SSMP.Game.Client.Save;

internal static class SlotContinuation {
    internal static void ClearMapState(JObject? transient) {
        if (transient == null) return;
        if (transient.ContainsKey("isInventoryOpen")) transient["isInventoryOpen"] = false;
        if (transient.ContainsKey("disablePause")) transient["disablePause"] = false;
    }

    internal readonly record struct AnchorEntry(int Slot, string Player, string Scene, int Room, string? Gate) {
        internal bool ContainsDoor(string doorScene, IEnumerable<string> suffixes) {
            var scene = Scene;
            return doorScene == scene || suffixes.Any(suffix => doorScene == scene + suffix);
        }
    }

    internal static string? EntryGate(string? actual, AnchorEntry? arrival, int slot, string player, string scene, int room) {
        if (actual != "dreamGate") return actual;
        return arrival is { } entry && entry.Slot == slot && entry.Player == player && entry.Scene == scene &&
               entry.Room == room && !string.IsNullOrEmpty(entry.Gate) && entry.Gate != "dreamGate" ? entry.Gate : null;
    }

    internal static QuickSaveRecord? ForTeam(QuickSaveRecord? anchor, IEnumerable<string> members, bool steelDecision) {
        if (anchor == null) return null;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in members) {
            if (member.Length == 0 || !keys.Add(member)) return null;
        }
        if (keys.SetEquals(anchor.Players.Keys)) return anchor;
        if (steelDecision) throw new InvalidDataException("The saved team is different.");
        return null;
    }

    internal static JObject? MemberProgress(int slot, int savedSlot, string player, string savedPlayer,
        bool coOpSlot, JObject? native, JObject captured, JObject? stamped) {
        if (!coOpSlot || slot <= 0 || slot != savedSlot || player != savedPlayer ||
            native?["playerData"] is not JObject pd || captured["playerData"] is not JObject previous) return null;
        var mode = (int?) pd["permadeathMode"] ?? 0;
        return mode is 0 or 1 && mode == ((int?) previous["permadeathMode"] ?? 0) ? stamped ?? captured : null;
    }

    internal static bool CanRespawn(JObject progress, bool captured, bool steelPending) =>
        !captured && !steelPending && progress["sceneData"] is JObject && progress["playerData"] is JObject data &&
        data["permadeathMode"]?.Type == JTokenType.Integer && (int?) data["permadeathMode"] == 0 &&
        data["health"]?.Type == JTokenType.Integer && (int?) data["health"] == 0 &&
        data["maxHealth"]?.Type == JTokenType.Integer && (int?) data["maxHealth"] > 0 &&
        data["respawnScene"] is JValue { Value: string { Length: > 0 } } &&
        data["respawnMarkerName"] is JValue { Value: string { Length: > 0 } };

    internal static JObject? RecoverEmptySlot(int slot, int savedSlot, string player, string savedPlayer,
        long generation, bool authoritativeHost, string host, IEnumerable<string> savedMembers, JObject captured) {
        if (slot <= 0 || slot != savedSlot || player.Length == 0 || player != savedPlayer ||
            generation <= 0 || generation > DateTime.MaxValue.Ticks || !authoritativeHost ||
            host.Length == 0 || host == player || !savedMembers.Contains(host, StringComparer.Ordinal) ||
            captured["playerData"] is not JObject data || captured["sceneData"] is not JObject ||
            data["health"]?.Type != JTokenType.Integer || (int) data["health"]! <= 0) return null;
        var mode = data["permadeathMode"];
        return mode == null || mode.Type == JTokenType.Integer && (int) mode is 0 or 1 ? captured : null;
    }

    internal static bool IsMissingFile(string? path) {
        if (string.IsNullOrEmpty(path)) return false;
        try {
            File.GetAttributes(path);
            return false;
        } catch (FileNotFoundException) {
            return true;
        } catch (DirectoryNotFoundException) {
            return true;
        }
    }

    internal static void WriteEmptySlot(Func<bool> isEmpty, Action<Action<bool>> write, Action<bool> done) {
        bool empty;
        try {
            empty = isEmpty();
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            empty = false;
        }
        if (empty) write(done);
        else done(false);
    }
}
