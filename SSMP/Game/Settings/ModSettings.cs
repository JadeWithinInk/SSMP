using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using SSMP.Api.Client;
using SSMP.Game.Client.Save;
using SSMP.Serialization;
using SSMP.Ui.Menu;
using SSMP.Util;

namespace SSMP.Game.Settings;

/// <summary>
/// Settings class that stores user preferences.
/// </summary>
internal class ModSettings : IModSettings {
    /// <summary>
    /// The name of the file containing the mod settings.
    /// </summary>
    private const string ModSettingsFileName = "modsettings.json";

    /// <inheritdoc/>
    public event System.Action<string>? ChangedEvent;
    
    /// <summary>
    /// The authentication key for the user.
    /// </summary>
    public string? AuthKey { get; set; }

    /// <summary>
    /// The keybinds for SSMP.
    /// </summary>
    [JsonConverter(typeof(PlayerActionSetConverter))]
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public Keybinds Keybinds { get; private set; } = new();

    public bool CoopActionsHintShown { get; set; }

    /// <inheritdoc/>
    public string ConnectAddress {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangedEvent?.Invoke(nameof(ConnectAddress));
        }
    } = "";

    /// <inheritdoc/>
    public int ConnectPort {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangedEvent?.Invoke(nameof(ConnectPort));
        }
    } = -1;

    /// <inheritdoc/>
    public string Username {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangedEvent?.Invoke(nameof(Username));
        }
    } = "";

    /// <inheritdoc/>
    public bool DisplayPing {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangedEvent?.Invoke(nameof(DisplayPing));
        }
    } = true;

    public bool CheckModUpdates { get; set; } = true;
    public bool ShowUpdatePrompt { get; set; } = true;
    public bool ShowInstalledChanges { get; set; } = true;
    public string LastInstalledVersion { get; set; } = "";
    public string LastPromptedVersion { get; set; } = "";
    public string SkippedVersion { get; set; } = "";
    public bool ShowEncounterDps { get; set; } = true;
    public VitalsMode TeammateVitals { get; set; } = VitalsMode.Combat;

    /// <summary>
    /// Whether to outline the local map icon in this player's cloak colour.
    /// </summary>
    public bool OutlineOwnMapIcon {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangedEvent?.Invoke(nameof(OutlineOwnMapIcon));
        }
    } = true;

    public bool OutlineOwnHeroInFights {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangedEvent?.Invoke(nameof(OutlineOwnHeroInFights));
        }
    } = true;

    public int? CloakRgb { get; set; }
    public bool OriginalCloak { get; set; }

    /// <summary>
    /// Whether to draw the health bars of creatures that were hurt: above their heads, and along the bottom of the
    /// screen for a boss (see Ui.EnemyHealthBars). Only on this machine. Off unless a player
    /// switches them on, as the game itself has none (USER 10-13: 血条最好默认关).
    /// </summary>
    public bool ShowEnemyHealthBars {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangedEvent?.Invoke(nameof(ShowEnemyHealthBars));
        }
    }

    /// <summary>
    /// Local opacity preset for teammates' tool and Silk Skill effects.
    /// </summary>
    public string TeammateEffects {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangedEvent?.Invoke(nameof(TeammateEffects));
        }
    } = "normal";

    /// <summary>
    /// Set of addon names for addons that are disabled by the user.
    /// </summary>
    // ReSharper disable once AutoPropertyCanBeMadeGetOnly.Global
    public HashSet<string> DisabledAddons { get; set; } = [];

    /// <summary>
    /// The last used server settings in a hosted server.
    /// </summary>
    public ServerSettings? ServerSettings { get; set; }

    /// <summary>
    /// The settings for the MatchMaking Server (MMS).
    /// </summary>
    public MmsSettings MmsSettings { get; set; } = new();

    public LastRoom? LastRoom { get; set; }
    
    /// <summary>
    /// Load the mod settings from file or create a new instance.
    /// </summary>
    /// <returns>The mod settings instance.</returns>
    public static ModSettings Load() {
        var path = FileUtil.GetConfigPath();
        var filePath = Path.Combine(path, ModSettingsFileName);
        if (!Directory.Exists(path)) {
            return New();
        }

        // Try to load the mod settings from the file or construct a new instance if the util returns null
        var modSettings = FileUtil.LoadObjectFromJsonFile<ModSettings>(filePath);

        return modSettings ?? New();

        ModSettings New() {
            var newModSettings = new ModSettings();
            newModSettings.Save();
            return newModSettings;
        }
    }

    /// <summary>
    /// Save the mod settings to file.
    /// </summary>
    public void Save() {
        var path = FileUtil.GetConfigPath();
        var filePath = Path.Combine(path, ModSettingsFileName);

        if (!Directory.Exists(path)) {
            Directory.CreateDirectory(path);
        }

        FileUtil.WriteObjectToJsonFile(this, filePath);
    }
}
