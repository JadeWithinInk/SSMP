using System;
using Newtonsoft.Json;
using SSMP.Api.Server;

// ReSharper disable UnusedAutoPropertyAccessor.Global
// ReSharper disable AutoPropertyCanBeMadeGetOnly.Global
// ReSharper disable StringLiteralTypo

namespace SSMP.Game.Settings;

/// <inheritdoc cref="IServerSettings" />
public class ServerSettings : IServerSettings, IEquatable<ServerSettings> {
    /// <inheritdoc />
    public event Action<string>? ChangeEvent;

    /// <inheritdoc />
    [SettingAlias("globalmapicons")]
    // Older configs saved AlwaysShowMapIcons=false even when the host never chose a sharing policy.
    [JsonProperty("ShareLocationWithoutCompass")]
    public bool AlwaysShowMapIcons {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(AlwaysShowMapIcons));
        }
    } = true;

    /// <inheritdoc />
    [SettingAlias("compassicon", "compassicons")]
    public bool OnlyBroadcastMapIconWithCompass {
        get;
        init {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(OnlyBroadcastMapIconWithCompass));
        }
    } = true;

    /// <inheritdoc />
    [SettingAlias("names")]
    public bool DisplayNames {
        get;
        init {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(DisplayNames));
        }
    } = true;

    /// <inheritdoc />
    [SettingAlias("skins")]
    public bool AllowSkins {
        get;
        init {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(AllowSkins));
        }
    } = true;

    /// <inheritdoc />
    [SettingAlias("enemyhp", "enemyhpmode")]
    public byte EnemyHealthMode {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(EnemyHealthMode));
        }
    }

    /// <inheritdoc />
    [SettingAlias("enemyhppower", "enemyhpexp")]
    public byte EnemyHealthExponentialFactor {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(EnemyHealthExponentialFactor));
        }
    } = 15;

    /// <inheritdoc />
    [SettingAlias("enemyhplinear")]
    public byte EnemyHealthLinearFactor {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(EnemyHealthLinearFactor));
        }
    } = 5;

    /// <inheritdoc />
    [SettingAlias("enemyhpfixed")]
    public byte EnemyHealthFixedFactor {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(EnemyHealthFixedFactor));
        }
    } = 15;

    /// <inheritdoc/>
    public bool AskBeforeSteelSoulDeath {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(AskBeforeSteelSoulDeath));
        }
    } = true;

    /// <inheritdoc/>
    [SettingAlias("localclash", "clashhitstop")]
    public bool LocalClashHitstop {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(LocalClashHitstop));
        }
    } = true;

    /// <inheritdoc />
    public bool CoopActions {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(CoopActions));
        }
    } = true;

    /// <inheritdoc />
    public bool CoopBounce {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(CoopBounce));
        }
    } = true;

    /// <inheritdoc />
    public bool CoopHeal {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(CoopHeal));
        }
    } = true;

    /// <inheritdoc />
    public bool CoopDuet {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(CoopDuet));
        }
    } = true;

    /// <inheritdoc />
    public bool CoopTether {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(CoopTether));
        }
    } = true;

    /// <inheritdoc />
    public bool CoopHandhold {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(CoopHandhold));
        }
    } = true;

    /// <inheritdoc />
    public bool CoopGuard {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(CoopGuard));
        }
    } = true;

    /// <inheritdoc />
    public bool CoopCrawl {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(CoopCrawl));
        }
    } = true;

    /// <inheritdoc />
    public bool CoopClash {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(CoopClash));
        }
    } = true;

    /// <inheritdoc />
    public bool CoopCrossSilk {
        get;
        set {
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(CoopCrossSilk));
        }
    } = true;

    /// <inheritdoc />
    public byte EnemyRosaryDropMultiplier {
        get;
        set {
            value = NormalizeDropMultiplier(value);
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(EnemyRosaryDropMultiplier));
        }
    }

    /// <inheritdoc />
    public byte EnemyShellShardDropMultiplier {
        get;
        set {
            value = NormalizeDropMultiplier(value);
            if (field == value) return;
            field = value;
            ChangeEvent?.Invoke(nameof(EnemyShellShardDropMultiplier));
        }
    }

    internal static byte NormalizeDropMultiplier(byte value) =>
        value <= (byte) EnemyDropMultiplier.Double ? value : (byte) EnemyDropMultiplier.Original;

    internal static bool IsEnemyDropRule(string name) =>
        name is nameof(EnemyRosaryDropMultiplier) or nameof(EnemyShellShardDropMultiplier);

    internal static bool IsCoopRule(string name) =>
        name is nameof(CoopActions) or nameof(CoopBounce) or nameof(CoopHeal) or nameof(CoopDuet) or
            nameof(CoopTether) or nameof(CoopHandhold) or nameof(CoopGuard) or nameof(CoopCrawl) or nameof(CoopClash) or
            nameof(CoopCrossSilk);

    internal static bool IsHostRule(string name) =>
        name == nameof(AskBeforeSteelSoulDeath) || IsEnemyDropRule(name) || IsCoopRule(name);

    /// <summary>
    /// Set all properties in this <see cref="ServerSettings"/> instance to the values from the given
    /// <see cref="ServerSettings"/> instance.
    /// </summary>
    /// <param name="serverSettings">The instance to copy from.</param>
    public void SetAllProperties(ServerSettings serverSettings) => SetAllProperties(serverSettings, true);

    internal void SetAllProperties(ServerSettings serverSettings, bool includeHostRules) {
        // Use reflection to copy over all properties into this object
        foreach (var prop in GetType().GetProperties()) {
            if (!prop.CanRead || !prop.CanWrite || (!includeHostRules && IsHostRule(prop.Name))) {
                continue;
            }

            prop.SetValue(this, prop.GetValue(serverSettings, null), null);
        }
    }

    /// <summary>
    /// Get a copy of this instance of the server settings.
    /// </summary>
    /// <returns>A new instance of the server settings with the same values as this instance.</returns>
    public ServerSettings GetCopy() {
        var serverSettings = new ServerSettings();
        serverSettings.SetAllProperties(this);

        return serverSettings;
    }

    /// <inheritdoc />
    public bool Equals(ServerSettings other) {
        if (ReferenceEquals(null, other)) {
            return false;
        }
    
        if (ReferenceEquals(this, other)) {
            return true;
        }
    
        foreach (var prop in GetType().GetProperties()) {
            if (!prop.CanRead) {
                continue;
            }
    
            if (prop.GetValue(this) != prop.GetValue(other)) {
                return false;
            }
        }
    
        return true;
    }
    
    /// <inheritdoc />
    public override bool Equals(object? obj) {
        if (ReferenceEquals(null, obj)) {
            return false;
        }
    
        if (ReferenceEquals(this, obj)) {
            return true;
        }
    
        if (obj.GetType() != GetType()) {
            return false;
        }
    
        return Equals((ServerSettings) obj);
    }
    
    /// <inheritdoc />
    public override int GetHashCode() {
        unchecked {
            var hashCode = 0;
            var first = true;
            foreach (var prop in GetType().GetProperties()) {
                if (!prop.CanRead) {
                    continue;
                }
                
                var propHashCode = prop.GetValue(this).GetHashCode();
    
                if (first) {
                    hashCode = propHashCode;
                    first = false;
                    continue;
                }
    
                hashCode = (hashCode * 397) ^ propHashCode;
            }
    
            return hashCode;
        }
    }
    
    /// <summary>
    /// Indicates whether one <see cref="ServerSettings"/> is equal to another <see cref="ServerSettings"/>.
    /// </summary>
    /// <param name="left">The first <see cref="ServerSettings"/> to compare.</param>
    /// <param name="right">The second <see cref="ServerSettings"/> to compare.</param>
    /// <returns>true if <paramref name="left"/> is equal to <paramref name="right"/>; false otherwise.</returns>
    public static bool operator ==(ServerSettings? left, ServerSettings? right) {
        return Equals(left, right);
    }
    
    /// <summary>
    /// Indicates whether one <see cref="ServerSettings"/> is not equal to another <see cref="ServerSettings"/>.
    /// </summary>
    /// <param name="left">The first <see cref="ServerSettings"/> to compare.</param>
    /// <param name="right">The second <see cref="ServerSettings"/> to compare.</param>
    /// <returns>true if <paramref name="left"/> is not equal to <paramref name="right"/>; false otherwise.</returns>
    public static bool operator !=(ServerSettings? left, ServerSettings? right) {
        return !Equals(left, right);
    }
}
