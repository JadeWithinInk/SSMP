using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using SSMP.Game.Settings;

namespace SSMP.Api.Server;

/// <summary>
/// The server manager that handles server state.
/// </summary>
public interface IServerManager {
    /// <summary>
    /// A read-only collection of all connected players.
    /// </summary>
    IReadOnlyCollection<IServerPlayer> Players { get; }

    /// <summary>
    /// A read-only <see cref="ServerSettings"/> that contains the settings related to gameplay.
    /// </summary>
    IServerSettings ServerSettings { get; }

    /// <summary>
    /// Get a specific player by their ID.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <returns>The player with the given ID, or null if no such player exists.</returns>
    IServerPlayer? GetPlayer(ushort id);

    /// <summary>
    /// Try to get a specific player by their ID.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="player">The parameter that will contain the player if it exists.</param>
    /// <returns>True if the player was found, false otherwise.</returns>
    bool TryGetPlayer(ushort id, [MaybeNullWhen(false)] out IServerPlayer player);

    /// <summary>
    /// Apply the given <see cref="ServerSettings"/> to the game. Will copy all property values to the used
    /// <see cref="ServerSettings"/> instance and network the changes to all players.
    /// </summary>
    /// <param name="serverSettings">The <see cref="ServerSettings"/> to apply.</param>
    void ApplyServerSettings(ServerSettings serverSettings);

    /// <summary>
    /// Event that is called when a player connects to the server.
    /// </summary>
    event Action<IServerPlayer> PlayerConnectEvent;

    /// <summary>
    /// Event that is called when a player disconnects from the server.
    /// </summary>
    event Action<IServerPlayer> PlayerDisconnectEvent;

    /// <summary>
    /// Event that is called when a player enters a scene.
    /// </summary>
    event Action<IServerPlayer> PlayerEnterSceneEvent;

    /// <summary>
    /// Event that is called when a player leaves a scene.
    /// </summary>
    event Action<IServerPlayer> PlayerLeaveSceneEvent;

    /// <summary>
    /// Event that is called when the server shuts down.
    /// </summary>
    event Action ServerShutdownEvent;
}
