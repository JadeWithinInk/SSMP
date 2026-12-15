using System;
using System.IO;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Skin;

internal static class LegacyPlayerColor {
    internal const string PluginGuid = "com.PDE26jjk.PlayerColor";

    public static void Initialize() {
        if (!Chainloader.PluginInfos.TryGetValue(PluginGuid, out var info) ||
            info.Instance is not { } plugin || !plugin.enabled) {
            return;
        }

        if (info.Metadata.Version != new Version(0, 0, 3) ||
            plugin.GetType().FullName != "silksong_PlayerColor.PlayerColor") {
            Logger.Warn("Unrecognized Player Color build. Turn off its cloak colour to avoid drawing the cloak twice.");
            return;
        }

        // 0.0.3 removes its own Harmony patches and scene listener in OnDisable, but leaves both invokes pending.
        plugin.CancelInvoke("WaitForGameManager");
        plugin.CancelInvoke("InitMaskTexture");
        plugin.enabled = false;
        Logger.Info("SSMP handles cloak colours this session. Player Color 0.0.3 is inactive.");
    }

    public static Color? PreviousColour() {
        try {
            var zh = Lang.IsChinese;
            var sectionName = zh ? "0 全局" : "0 Global";
            var toggleKey = zh ? "更改斗篷颜色" : "Change Cloak Color";
            var colourKey = zh ? "目标颜色" : "Target Color";
            var config = Chainloader.PluginInfos.TryGetValue(PluginGuid, out var info) ? info.Instance?.Config : null;
            if (config != null && config.TryGetEntry(sectionName, toggleKey, out ConfigEntry<bool> use)) {
                return use.Value && config.TryGetEntry(sectionName, colourKey, out ConfigEntry<Color> target)
                    ? target.Value
                    : null;
            }

            var path = config?.ConfigFilePath ?? Path.Combine(Paths.ConfigPath, PluginGuid + ".cfg");
            if (!File.Exists(path)) {
                return null;
            }

            (bool? Enabled, string? Hex) english = default, chinese = default;
            var section = "";
            foreach (var raw in File.ReadLines(path)) {
                var line = raw.Trim();
                if (line.StartsWith("[", StringComparison.Ordinal)) {
                    section = line;
                    continue;
                }

                var split = line.IndexOf('=');
                if (split < 1 || section is not ("[0 Global]" or "[0 全局]")) {
                    continue;
                }

                ref var entry = ref (section == "[0 全局]" ? ref chinese : ref english);
                var key = line.Substring(0, split).Trim();
                var value = line.Substring(split + 1).Trim();
                if (key is "Change Cloak Color" or "更改斗篷颜色") {
                    entry.Enabled = bool.TryParse(value, out var enabled) && enabled;
                } else if (key is "Target Color" or "目标颜色") {
                    entry.Hex = value;
                }
            }

            var active = zh ? chinese : english;
            if (active == default) {
                active = zh ? english : chinese;
            }

            return active.Enabled == true && active.Hex != null &&
                   ColorUtility.TryParseHtmlString("#" + active.Hex.TrimStart('#'), out var colour)
                ? colour
                : null;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Logger.Warn("Could not read the previous Player Color configuration.");
            return null;
        }
    }
}
