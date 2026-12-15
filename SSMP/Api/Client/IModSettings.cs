using System;

namespace SSMP.Api.Client;

/// <summary>
/// Client settings.
/// </summary>
public interface IModSettings {
    /// <summary>
    /// Event triggered whenever any of the mod settings are changed.
    /// </summary>
    event Action<string>? ChangedEvent;

    /// <summary>
    /// The last used address to join a server.
    /// </summary>
    string ConnectAddress { get; }

    /// <summary>
    /// The last used port to join a server.
    /// </summary>
    int ConnectPort { get; }

    /// <summary>
    /// The last used username to join a server.
    /// </summary>
    string Username { get; }

    /// <summary>
    /// Whether to display a UI element for the ping.
    /// </summary>
    bool DisplayPing { get; }
}
