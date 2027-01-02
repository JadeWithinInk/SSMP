using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using SSMP.Util;
using SSMP.Api.Server;
using SSMP.Game.Settings;
using SSMP.Logging;
using SSMP.Math;
using SSMP.Networking;
using SSMP.Networking.Packet;
using SSMP.Networking.Packet.Data;
using SSMP.Networking.Packet.Update;
using SSMP.Networking.Server;
using SSMP.Networking.Transport.Common;

// ReSharper disable InconsistentlySynchronizedField

namespace SSMP.Game.Server;

/// <summary>
/// Class that manages the server state (similar to ClientManager). For example the current scene of
/// each player, to prevent sending redundant traffic.
/// </summary>
internal abstract partial class ServerManager {
    #region Internal server manager variables and properties

    /// <summary>
    /// The maximum length of a username, for validation purposes in multiple places.
    /// </summary>
    public const int MaxUsernameLength = 20;

    /// <summary>
    /// The net server instance.
    /// </summary>
    private readonly NetServer _netServer;
    private readonly object _roomPauseLock = new();
    private RoomPauseState _roomPause;

    internal void BeginQuickEpoch(ulong epoch, IEnumerable<ushort> guests) {
        var host = _playerData.Values.FirstOrDefault(IsRoomHost);
        if (host != null) {
            _netServer.BeginQuickEpoch(epoch, guests.Append(host.Id), id => {
                if (id == host.Id) {
                    lock (_bossParty) {
                        _bossParty.Clear();
                    }
                }
                if (_playerData.TryGetValue(id, out var player)) player.ResetSpatialState();
            });
        }
    }

    /// <summary>
    /// The packet manager instance for register and deregistering packet handlers.
    /// </summary>
    private readonly PacketManager _packetManager;

    /// <summary>
    /// Dictionary mapping player IDs to their server player data instances.
    /// </summary>
    private readonly ConcurrentDictionary<ushort, ServerPlayerData> _playerData;

    /// <summary>
    /// How many times the players were told of a change of someone's settings. It numbers what they are told, counted
    /// across all players, so that a game takes in none older than one it has, also of a player who got the ID of one
    /// who left.
    /// </summary>
    private ushort _settingVersion;

    /// <summary>
    /// What the name of a room that is over has after the name of its scene, followed by its number (see
    /// <see cref="EndRoom"/>). No scene has it in its name: it is not a character a file may have in its name.
    /// </summary>
    private const string EndedRoomMark = "|ended ";

    /// <summary>
    /// How many rooms have been over, which numbers the names they are kept under (see <see cref="EndRoom"/>).
    /// </summary>
    private uint _roomsEnded;

    /// <summary>
    /// The server settings.
    /// </summary>
    public readonly ServerSettings InternalServerSettings;

    protected abstract bool IsRoomHost(ServerPlayerData player);

    /// <summary>
    /// Lock to synchronize Start/Stop operations, ensuring cleanup completes before restart.
    /// </summary>
    private readonly object _serverStateLock = new();

    #endregion

    protected ICollection<ServerPlayerData> Players => _playerData.Values;
    protected IServerSettings ServerSettings => InternalServerSettings;
    protected event Action<ServerPlayerData>? PlayerConnectEvent;
    protected event Action<ServerPlayerData>? PlayerDisconnectEvent;
    protected event Action? ServerShutdownEvent;

    /// <summary>
    /// Called once in a stretch in which nothing arrives from a player whose link has carried things, as the link to
    /// them is being made anew, with their ID and name. The stretch ends in things arriving again
    /// (<see cref="PlayerLinkBack"/>) or in the player timing out. Called on a thread of the network.
    /// </summary>
    internal event Action<ushort, string>? PlayerLinkStalled;

    /// <summary>
    /// Called when something arrives from a player after a stretch of at least two seconds in which nothing did, with
    /// their ID. Called on a thread of the network.
    /// </summary>
    internal event Action<ushort>? PlayerLinkBack;

    /// <summary>
    /// Constructs the server manager.
    /// </summary>
    /// <param name="netServer">The net server instance.</param>
    /// <param name="packetManager">The packet manager instance.</param>
    /// <param name="serverSettings">The server settings.</param>
    protected ServerManager(
        NetServer netServer,
        PacketManager packetManager,
        ServerSettings serverSettings
    ) {
        _netServer = netServer;
        _packetManager = packetManager;
        InternalServerSettings = serverSettings;
        _playerData = new ConcurrentDictionary<ushort, ServerPlayerData>();
    }

    #region Internal server manager methods

    /// <summary>
    /// Initializes the server manager.
    /// </summary>
    public virtual void Initialize() {
        // Register a timeout handler
        _netServer.ClientTimeoutEvent += OnClientTimeout;

        // Register server shutdown handler
        _netServer.ShutdownEvent += OnServerShutdown;

        // Register a handler for when a client wants to connect
        _netServer.ConnectionRequestEvent += OnConnectionRequest;
        _netServer.WaitingClientReady += OnWaitingReady;
        _netServer.WaitingClientLeft += OnPlayerDisconnect;

        // And one for when something arrives from a client after a stretch in which nothing did
        _netServer.ClientReceiveResumedEvent += OnClientReceiveResumed;

        // And one for when the link to a client is being made anew after a long stretch in which nothing arrived
        _netServer.ClientLinkStalledEvent += OnClientLinkStalled;

        // And for when the link to a client is held up for a moment either way, and when that is over
        _netServer.ClientLinkHeldUpEvent += OnClientLinkHeldUp;
        _netServer.ClientLinkFreedEvent += OnClientLinkFreed;
    }

    /// <summary>
    /// Register the packet handlers for handling incoming packet data.
    /// </summary>
    private void RegisterPacketHandlers() {
        Logger.Debug("Registering packet handlers");

        _packetManager.RegisterServerUpdatePacketHandler<ServerPlayerEnterScene>(
            ServerUpdatePacketId.PlayerEnterScene,
            OnClientEnterScene
        );
        _packetManager.RegisterServerUpdatePacketHandler<ServerPlayerLeaveScene>(
            ServerUpdatePacketId.PlayerLeaveScene,
            OnClientLeaveScene
        );
        _packetManager.RegisterServerUpdatePacketHandler<PlayerUpdate>(
            ServerUpdatePacketId.PlayerUpdate,
            OnPlayerUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler<PlayerMapUpdate>(
            ServerUpdatePacketId.PlayerMapUpdate,
            OnPlayerMapUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler(
            ServerUpdatePacketId.PlayerDisconnect,
            OnPlayerDisconnect
        );
        _packetManager.RegisterServerUpdatePacketHandler(
            ServerUpdatePacketId.SemiPersistentReset,
            OnSemiPersistentReset
        );
        _packetManager.RegisterServerUpdatePacketHandler(
            ServerUpdatePacketId.SceneResyncRequest,
            OnSceneResyncRequest
        );
        _packetManager.RegisterServerUpdatePacketHandler<BattleSceneUpdate>(
            ServerUpdatePacketId.BattleSceneUpdate,
            OnBattleSceneUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler<BossRoomUpdate>(
            ServerUpdatePacketId.BossRoomUpdate,
            OnBossRoomUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler<CoopSaveUpdate>(
            ServerUpdatePacketId.CoopSaveUpdate,
            OnCoopSaveUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler<ChatMessage>(ServerUpdatePacketId.Chat, OnChat);
        _packetManager.RegisterServerUpdatePacketHandler<RoomPauseRequest>(
            ServerUpdatePacketId.RoomPauseRequest,
            OnRoomPauseRequest
        );
        _packetManager.RegisterServerUpdatePacketHandler<CoopHitUpdate>(
            ServerUpdatePacketId.CoopHitUpdate,
            OnCoopHitUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler<CoopCheckUpdate>(
            ServerUpdatePacketId.CoopCheckUpdate,
            OnCoopCheckUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler<ServerPlayerSettingUpdate>(
            ServerUpdatePacketId.PlayerSetting,
            OnPlayerSettingUpdate
        );
    }

    /// <summary>
    /// Deregister the packet handlers for handling incoming packet data.
    /// </summary>
    private void DeregisterPacketHandlers() {
        Logger.Debug("Deregistering packet handlers");

        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerEnterScene);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerLeaveScene);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerUpdate);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerMapUpdate);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerDisconnect);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.SemiPersistentReset);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.SceneResyncRequest);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.BattleSceneUpdate);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.BossRoomUpdate);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.CoopSaveUpdate);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.Chat);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.RoomPauseRequest);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.CoopHitUpdate);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.CoopCheckUpdate);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerSetting);
    }

    /// <summary>
    /// Starts a server with the given port.
    /// </summary>
    /// <param name="port">The port the server should run on.</param>
    /// <param name="transportServer">The transport server to use.</param>
    public void Start(int port, IEncryptedTransportServer transportServer) {
        lock (_serverStateLock) {
            if (_netServer.IsStarted) {
                Logger.Info("Server was running, shutting it down before starting");
                StopInternal();
            }

            RegisterPacketHandlers();

            try {
                _netServer.Start(port, transportServer);
            } catch {
                DeregisterPacketHandlers();
                throw;
            }
        }
    }

    /// <summary>
    /// Stops the currently running server.
    /// </summary>
    public void Stop() {
        lock (_serverStateLock) {
            StopInternal();
        }
    }

    /// <summary>
    /// Internal stop logic without locking (called from Start and Stop).
    /// </summary>
    private void StopInternal() {
        if (!_netServer.IsStarted) return;

        // Before shutting down, send TCP packets to all clients indicating
        // that the server is shutting down
        _netServer.SetDataForAllClients(updateManager => { updateManager.SetDisconnect(DisconnectReason.Shutdown); });

        _netServer.Stop();

        DeregisterPacketHandlers();

        ClearRoom();
    }

    private void ClearRoom() {
        lock (_bossParty) {
            _lobbyHold = null;
            _waitingForBoss.Clear();
            _bossParty.Clear();
        }
        lock (_roomPauseLock) {
            _playerData.Clear();
            _heldUpTold.Clear();
            _roomPause = default;
        }
    }

    /// <summary>
    /// Whether this server is running, which is whether this game hosts one.
    /// </summary>
    internal bool IsRunning => _netServer.IsStarted;

    /// <summary>
    /// Called when the server settings are updated, and need to be broadcast.
    /// </summary>
    public void OnUpdateServerSettings() {
        if (!_netServer.IsStarted) {
            return;
        }

        _netServer.SetDataForAllClients(updateManager => { updateManager.UpdateServerSettings(InternalServerSettings); }
        );
    }

    /// <summary>
    /// Tells every other player which room a player is in now. The room goes to whoever is in it first, so this is
    /// how a game walking into a room knows beforehand whether there is someone in it.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="sceneName">The name of the scene the player is in, or empty while they are in none.</param>
    /// <param name="superseded">Queued fields replaced by the entry snapshot.</param>
    private void SendPlayerRoom(ushort id, string sceneName, PlayerUpdateType superseded = PlayerUpdateType.None) {
        foreach (var otherId in _playerData.Keys) {
            if (otherId != id) {
                _netServer.GetUpdateManagerForClient(otherId)?.AddPlayerRoomData(id, sceneName, superseded);
            }
        }
    }

    /// <summary>
    /// Callback method for when a player enters a scene.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="playerEnterScene">The ServerPlayerEnterScene packet data.</param>
    private void OnClientEnterScene(ushort id, ServerPlayerEnterScene playerEnterScene) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received EnterScene data from {id}, but player is not in mapping");
            return;
        }

        if (playerData.CurrentScene.Length != 0 && playerData.AcceptDeparture(playerEnterScene.OriginalOrder)) {
            HandlePlayerLeaveScene(playerData, false);
        }

        PlayerUpdateType superseded;
        lock (_bossParty) {
            if (!playerData.EnterScene(playerEnterScene, out superseded)) {
                return;
            }
            if (_bossParty.TracksVisits) {
                _bossParty.Leave(id, RemainingSeats(), false);
            }
            ResumeParty(playerData);
            ReleaseWaitingPlayers();
        }
        var newSceneName = playerEnterScene.NewSceneName;

        Logger.Info($"Received EnterScene data from ({id}, {playerData.Username}), new scene: {newSceneName}");

        SendPlayerRoom(id, newSceneName, superseded);
        OnClientEnterScene(playerData);
    }

    /// <summary>
    /// Method that handles a player entering a scene.
    /// </summary>
    /// <param name="playerData">The ServerPlayerData corresponding to the player.</param>
    /// <param name="resync">
    /// Whether this is the same arrival being answered again because the answer never reached the player, rather
    /// than a fresh one. Nothing is decided over: the room keeps the host it has and the other player, who was told
    /// the first time, is not told twice.
    /// </param>
    private void OnClientEnterScene(ServerPlayerData playerData, bool resync = false) {
        var enterSceneList = new List<ClientPlayerEnterScene>();
        var alreadyPlayersInScene = false;

        foreach (var (key, otherPlayerData) in _playerData) {
            if (key == playerData.Id || otherPlayerData.Disconnecting) {
                continue;
            }

            // Send the packet to all clients on the new scene
            // to indicate that this client has entered their scene
            if (otherPlayerData.CurrentScene.Equals(playerData.CurrentScene)) {
                if (!resync) {
                    Logger.Debug($"Sending EnterScene data to {key}");

                    _netServer.GetUpdateManagerForClient(key)?.AddPlayerEnterSceneData(
                        playerData.Id,
                        playerData.CurrentScene,
                        playerData.Position ?? Vector2.Zero,
                        playerData.Scale,
                        playerData.AnimationId
                    );
                }

                Logger.Debug($"Sending that {key} is already in scene to {playerData.Id}");

                alreadyPlayersInScene = true;

                // Also send a packet to the client that switched scenes,
                // notifying that these players are already in this new scene.
                enterSceneList.Add(
                    new ClientPlayerEnterScene {
                        Id = key,
                        SceneName = playerData.CurrentScene,
                        Position = otherPlayerData.Position ?? Vector2.Zero,
                        Scale = otherPlayerData.Scale,
                        AnimationClipId = otherPlayerData.AnimationId
                    }
                );
            }
        }

        // Answering again decides nothing again: the room keeps whoever has been running it, and this player
        // keeps whatever they already were. Running the choice a second time would hand the room to the player
        // whose first answer went missing, taking it off the one that has been playing it all along.
        var makeEnteringPlayerHost = resync ? playerData.IsSceneHost : !alreadyPlayersInScene;

        if (makeEnteringPlayerHost) {
            Logger.Debug($"Making {playerData.Id} the scene host");
            playerData.IsSceneHost = true;
        }

        _netServer.GetUpdateManagerForClient(playerData.Id)?.AddPlayerAlreadyInSceneData(
            enterSceneList,
            makeEnteringPlayerHost,
            playerData.CurrentScene
        );
    }

    /// <summary>
    /// Callback method for when a player leaves a scene.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="playerLeaveScene">The leave scene data for the player.</param>
    private void OnClientLeaveScene(ushort id, ServerPlayerLeaveScene playerLeaveScene) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received LeaveScene data from {id}, but player is not in mapping");
            return;
        }

        if (playerData.AcceptDeparture(playerLeaveScene.OriginalOrder) &&
            SceneOf(playerData.CurrentScene) == playerLeaveScene.SceneName) {
            HandlePlayerLeaveScene(playerData, false);
        }
    }

    /// <summary>
    /// Callback method for when a player update is received.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="playerUpdate">The PlayerUpdate packet data.</param>
    private void OnPlayerUpdate(ushort id, PlayerUpdate playerUpdate) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received PlayerUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        var accepted = playerData.ApplyUpdate(playerUpdate);
        var sceneFields = accepted & ~PlayerUpdateType.MapPosition;
        var globalFields = playerData.HasMapIcon && (InternalServerSettings.AlwaysShowMapIcons ||
                                                     InternalServerSettings.OnlyBroadcastMapIconWithCompass)
            ? accepted & PlayerUpdateType.MapPosition
            : PlayerUpdateType.None;

        if ((sceneFields | globalFields) == PlayerUpdateType.None) {
            return;
        }

        var scene = playerData.CurrentScene;
        foreach (var (otherId, otherPd) in _playerData) {
            if (otherId == id) {
                continue;
            }

            var fields = globalFields;
            if (sceneFields != PlayerUpdateType.None && string.Equals(otherPd.CurrentScene, scene)) {
                fields |= sceneFields;
            }

            if (fields != PlayerUpdateType.None) {
                _netServer.GetUpdateManagerForClient(otherId)?.QueuePlayerUpdate(id, playerUpdate, fields);
            }
        }
    }

    /// <summary>
    /// Tells a player who just joined which of the players already here show their head on the map, and where. A head
    /// is only said when it comes up or goes, and its place when it moves, so one that came up before the player joined
    /// was never said to them: a player who came back after losing the connection never saw the other's head again
    /// until the other took off their compass and put it back on.
    /// </summary>
    /// <param name="joinerId">The ID of the player who joined.</param>
    private void SendMapIconsToJoiner(ushort joinerId) {
        var updateManager = _netServer.GetUpdateManagerForClient(joinerId);
        if (updateManager == null) {
            return;
        }

        var placesShown = InternalServerSettings.AlwaysShowMapIcons ||
                          InternalServerSettings.OnlyBroadcastMapIconWithCompass;

        foreach (var (otherId, otherPd) in _playerData) {
            if (otherId == joinerId || otherPd.Disconnecting || !otherPd.HasMapIcon) {
                continue;
            }

            updateManager.UpdatePlayerMapIcon(otherId, true);

            if (placesShown && otherPd.MapPosition != null) {
                updateManager.UpdatePlayerMapPosition(otherId, otherPd.MapPosition);
            }
        }
    }

    /// <summary>
    /// Callback method for when a player map update is received from a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="playerMapUpdate">The PlayerMapUpdate packet data.</param>
    private void OnPlayerMapUpdate(ushort id, PlayerMapUpdate playerMapUpdate) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received PlayerMapUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        if (!playerData.ApplyMapIcon(playerMapUpdate)) return;

        foreach (var idPlayerDataPair in _playerData) {
            if (idPlayerDataPair.Key == id) {
                continue;
            }

            _netServer.GetUpdateManagerForClient(idPlayerDataPair.Key)?
                .UpdatePlayerMapIcon(id, playerData.HasMapIcon);

            if (playerData.HasMapIcon && playerData.MapPosition != null) {
                // If the player now has a map icon, we also send the map position
                _netServer.GetUpdateManagerForClient(idPlayerDataPair.Key)?
                    .UpdatePlayerMapPosition(id, playerData.MapPosition);
            }
        }
    }

    /// <summary>
    /// Callback method for when a player disconnect is received.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    private void OnPlayerDisconnect(ushort id) {
        ProcessPlayerDisconnect(id);
    }

    /// <summary>
    /// Handle a player leaving a scene by transition, disconnect or timeout.
    /// </summary>
    /// <param name="playerData">The player that left the scene.</param>
    /// <param name="disconnected">Whether the player disconnected from the server.</param>
    private void HandlePlayerLeaveScene(ServerPlayerData playerData, bool disconnected) {
        (string Scene, bool PendingRescue, string? Transfer)? departure;
        lock (_netServer.UpdateDispatchLock) {
            departure = ApplySceneDeparture(playerData, disconnected);
        }
        if (departure is not { } left) return;
        if (left.Transfer != null) Logger.Info(left.Transfer);

        var id = playerData.Id;
        lock (_bossParty) {
            if (disconnected && !((ICollection<KeyValuePair<ushort, ServerPlayerData>>) _playerData)
                    .Remove(new(id, playerData))) return;
            if (disconnected && _lobbyHold?.Host == playerData) {
                if (_lobbyHold.RematchSize != null) _bossParty.Clear();
                _lobbyHold = null;
            }
            if (_bossParty.TracksVisits) {
                _bossParty.Leave(id, RemainingSeats(), disconnected);
            }
            if (left.PendingRescue) ResumeReturnedParty(left.Scene);
            ReleaseWaitingPlayers();
        }
    }

    private (string Scene, bool PendingRescue, string? Transfer)? ApplySceneDeparture(
        ServerPlayerData playerData, bool disconnected
    ) {
        var id = playerData.Id;
        if (!_playerData.TryGetValue(id, out var current) || current != playerData) return null;
        var room = playerData.CurrentScene;
        if (!disconnected && room.Length == 0) {
            Logger.Warn($"Handling player leave scene for ID {id}, but there was no last scene registered");
            return null;
        }

        Logger.Info($"Handling player leave scene (dc: {disconnected}) for ID {id}, left scene: {room}");

        if (!disconnected) {
            _netServer.GetUpdateManagerForClient(id)?.ClearPendingSceneRole();
        }
        var pendingRescue = playerData.PendingRescue != 0;
        playerData.PendingRescue = 0;
        playerData.CurrentScene = "";
        SendPlayerRoom(id, "");

        var scenePlayers = new List<ServerPlayerData>();
        foreach (var (otherId, otherPlayer) in _playerData) {
            if (otherId != id && !otherPlayer.Disconnecting && otherPlayer.CurrentScene == room) {
                scenePlayers.Add(otherPlayer);
            }
        }

        // Run on by a player alive in it: one who died there for good is on their way out of it as well
        var newHost = scenePlayers.Find(player => player.IsSceneHost && !player.DiedForGood) ??
                      scenePlayers.Find(player => !player.DiedForGood);
        var transfer = playerData.IsSceneHost && newHost is { IsSceneHost: false }
            ? HandOverSceneHost(playerData, newHost, room, scenePlayers, "left scene") : null;

        var scene = SceneOf(room);
        if (!disconnected) {
            foreach (var otherPlayer in scenePlayers) {
                Logger.Info($"Sending leave scene packet to {otherPlayer.Id}");
                _netServer.GetUpdateManagerForClient(otherPlayer.Id)?.AddPlayerLeaveSceneData(id, scene);
            }
        }

        // In case there were no other players to make scene host, we still need to reset the leaving
        // player's status of scene host
        playerData.IsSceneHost = false;

        // Everyone left in it died there for good
        if (scenePlayers.Count > 0 && newHost == null && room.Length > 0 && room == scene) {
            EndRoom(room);
        }

        return (scene, pendingRescue, transfer);
    }

    /// <summary>
    /// Takes it that a player died for good in the room they are in (see <see cref="ServerPlayerData.DiedForGood"/>).
    /// Their game is on its way out of the room, and goes on running it as it was when they died until it leaves.
    /// Two players who both died came back into the room a moment apart, and the one who came back first was given
    /// what the game of the other kept running: the boss standing over the players it had killed, in a state that it
    /// never comes out of, where it stood for the rest of the fight (USER 11-03, 这个幽影直接不会动了，保持在开场姿势).
    /// So the room goes to a player still on their feet in it, and once nobody in it is, it is over (see
    /// <see cref="EndRoom"/>): those lying in their cocoons die as well, as nobody is coming for them. That is known
    /// here as soon as it is in the game of the player who said it, which heard of every member going down and
    /// standing up from here, so a member whose own word is held up on the way does not leave the room going on.
    /// </summary>
    /// <param name="playerData">The player.</param>
    /// <param name="report">The rescue keys known to the sender when the last player fell.</param>
    private void MarkDiedForGood(ServerPlayerData playerData, CoopSaveUpdate report) {
        if (playerData.DiedForGood) {
            return;
        }

        playerData.DiedForGood = true;
        if (playerData.PendingRescue != 0) {
            lock (_bossParty) {
                playerData.PendingRescue = 0;
                _bossParty.Prune(RemainingSeats());
                ResumeReturnedParty(SceneOf(playerData.CurrentScene));
                ReleaseWaitingPlayers();
            }
        }
        var room = playerData.CurrentScene;
        if (room.Length == 0 || room != SceneOf(room)) {
            Logger.Info($"({playerData.Id}, {playerData.Username}) died for good, in no room that goes on");
            return;
        }

        var inTheRoom = new List<ServerPlayerData>();
        foreach (var other in _playerData.Values) {
            if (other.Id != playerData.Id && !other.Disconnecting && other.CurrentScene == room) {
                inTheRoom.Add(other);
            }
        }

        var successor = inTheRoom.Find(other => !other.DiedForGood && !other.Down) ??
                        inTheRoom.Find(other => !other.DiedForGood && other.Down &&
                            Client.Save.RescueReport.IsEarlier(report, other.RescueKey, id => id == other.Id));
        Logger.Info(
            $"({playerData.Id}, {playerData.Username}) died for good in '{room}', " +
            (successor == null
                ? "with nobody on their feet left in it"
                : $"with ({successor.Id}, {successor.Username}) still in it, down={successor.Down}")
        );

        if (successor == null) {
            EndRoom(room, report);
            lock (_bossParty) {
                if (_bossParty.Waiting) {
                    _bossParty.Prune(RemainingSeats());
                    ReleaseWaitingPlayers();
                }
            }
        } else if (playerData.IsSceneHost) {
            inTheRoom.Add(playerData);
            Logger.Info(HandOverSceneHost(playerData, successor, room, inTheRoom, "died for good"));
        }
    }

    /// <summary>
    /// Ends the room of a scene that nobody alive is in any more, as each game's own death ends it, which brings its
    /// player back into a room loaded anew: whoever comes into the scene next runs it from the start, as their game has
    /// it. The players still in it, who died there, are kept in it under a name of its own until their games leave it,
    /// and what they send goes to each other alone: it is still the room on their screens, and nothing of it reaches
    /// the scene that the others come back into.
    /// </summary>
    /// <param name="sceneName">The name of the scene.</param>
    /// <param name="report">The last player's report, before the waiting teammates confirm their own outcomes.</param>
    private void EndRoom(string sceneName, CoopSaveUpdate? report = null) {
        var ended = $"{sceneName}{EndedRoomMark}{++_roomsEnded}";
        var names = new List<string>();
        foreach (var player in _playerData.Values) {
            if (player.CurrentScene == sceneName) {
                var index = report?.Amounts.IndexOf(player.Id) ?? -1;
                if (player.Down && !player.DiedForGood && player.RescueKey != 0 && report is { Part: 1 } &&
                    report.Amounts.Count == report.Names.Count && index >= 0 &&
                    report.Names[index] == Client.Save.SteelRescueTeam.KeyText(player.RescueKey)) {
                    player.PendingRescue = player.RescueKey;
                }
                player.CurrentScene = ended;
                names.Add(player.Username);

                // Out of the room for the games of the others too: one that comes into it next starts another visit of
                // it (CoopSave.RoomVisits)
                SendPlayerRoom(player.Id, "");
            }
        }

        Logger.Info(
            $"Nobody alive is in '{sceneName}' any more, so the room is over: whoever comes in next runs it anew, " +
            $"and {string.Join(", ", names)} go(es) on in it as '{ended}' until they leave"
        );
    }

    private void RestoreRescuedPlayer(ServerPlayerData player) {
        var scene = SceneOf(player.CurrentScene);
        if (scene == player.CurrentScene || player.DiedForGood) return;
        _netServer.GetUpdateManagerForClient(player.Id)?.ClearPendingSceneRole();
        player.IsSceneHost = false;
        player.PendingRescue = 0;
        player.CurrentScene = scene;
        SendPlayerRoom(player.Id, scene);
        OnClientEnterScene(player);
        lock (_bossParty) {
            ResumeReturnedParty(scene);
        }
    }

    /// <summary>
    /// Has another player run a room in place of the one who did, and tells the players in it.
    /// </summary>
    /// <param name="from">The player who ran it.</param>
    /// <param name="to">The player who runs it now.</param>
    /// <param name="sceneName">The name of the scene.</param>
    /// <param name="told">The players in it to tell.</param>
    /// <param name="why">What the player who ran it did, for the log.</param>
    private string HandOverSceneHost(
        ServerPlayerData from,
        ServerPlayerData to,
        string sceneName,
        List<ServerPlayerData> told,
        string why
    ) {
        to.IsSceneHost = true;
        from.IsSceneHost = false;

        foreach (var player in told) {
            _netServer.GetUpdateManagerForClient(player.Id)?.SetSceneHostTransfer(sceneName, demote: player != to);
        }
        return $"Player {from.Id} {why}. Host transferred to {to.Id} in scene {sceneName}";
    }

    /// <summary>
    /// The room that what a player says of the given scene goes to: theirs, while they are in a room of that scene that
    /// is over (see <see cref="EndRoom"/>), so that it reaches only the others still in it.
    /// </summary>
    /// <param name="sender">The player.</param>
    /// <param name="sceneName">The scene they named.</param>
    private static string RoomOf(ServerPlayerData sender, string sceneName) {
        return SceneOf(sender.CurrentScene) == sceneName ? sender.CurrentScene : sceneName;
    }

    /// <summary>
    /// The scene of a room: the room itself, or the scene of a room that is over (see <see cref="EndRoom"/>).
    /// </summary>
    /// <param name="room">The room.</param>
    private static string SceneOf(string room) {
        var mark = room.IndexOf(EndedRoomMark, StringComparison.Ordinal);
        return mark < 0 ? room : room.Substring(0, mark);
    }

    /// <summary>
    /// Process a disconnect for the player with the given ID.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="expired">The original connection when it timed out, otherwise null.</param>
    private void ProcessPlayerDisconnect(ushort id, NetServerClient? expired = null) {
        var timeout = expired != null;
        bool waiting;
        object? token;
        ServerPlayerData? playerData;
        ServerUpdateManager[] recipients = [];
        lock (_bossParty) {
            waiting = _waitingForBoss.TryGetValue(id, out var joining);
            if (expired != null && joining != null && joining.Client != expired) return;
            if (waiting) _waitingForBoss.Remove(id);
            _playerData.TryGetValue(id, out playerData);
            token = joining?.Client.ConnectionToken ?? playerData?.ConnectionToken;
            if (!waiting && expired != null && playerData?.ConnectionToken != expired.ConnectionToken) return;
            if (!waiting && playerData != null) {
                if (playerData.Disconnecting) return;
                playerData.Disconnecting = true;
                recipients = _playerData.Keys.Where(otherId => otherId != id)
                    .Select(_netServer.GetUpdateManagerForClient).OfType<ServerUpdateManager>().ToArray();
            }
        }
        if (!timeout && !_netServer.OnClientDisconnect(id, token)) timeout = true;

        if (waiting || playerData == null || !_playerData.TryGetValue(id, out var current) || current != playerData) {
            return;
        }

        // A player who leaves while held up is not said to be back, and whoever gets their ID next starts afresh
        _heldUpTold.TryRemove(id, out _);

        foreach (var recipient in recipients) {
            if (!_playerData.TryGetValue(id, out current) || current != playerData) return;
            recipient.AddPlayerDisconnectData(id, playerData.Username, timeout);
        }

        // Taken out of the mapping by what is called next, and not here. Here was too early: the first thing it does
        // is look the player up, so it found nothing, said so and gave up - on every disconnect there has ever been.
        // What it gave up on was handing the scene host to whoever is left, and telling the other player that this one
        // has left the room.
        if (!_playerData.TryGetValue(id, out current) || current != playerData) return;
        HandlePlayerLeaveScene(playerData, true);

        try {
            PlayerDisconnectEvent?.Invoke(playerData);
        } catch (Exception e) {
            Logger.Error($"Exception thrown while invoking PlayerDisconnect event:\n{e}");
        }
    }

    /// <summary>
    /// Callback for something arriving from a player after a stretch in which nothing did, which the game that hosts
    /// hears of (<see cref="PlayerLinkBack"/>).
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    private void OnClientReceiveResumed(ushort id) {
        PlayerLinkBack?.Invoke(id);
    }

    /// <summary>
    /// Callback for the link to a player being made anew after a long stretch in which nothing arrived from them
    /// (NetServer.ClientLinkStalledEvent), which the game that hosts tells its player of
    /// (ClientManager.OnPlayerLinkStalled).
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    private void OnClientLinkStalled(ushort id) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            return;
        }

        PlayerLinkStalled?.Invoke(id, playerData.Username);
    }

    internal bool HasDirectLink(ushort id) => _netServer.GetUpdateManagerForClient(id)?.ActiveDatagramLimit > 0;

    /// <summary>
    /// Whether nothing has arrived from a player for as long as <see cref="PlayerLinkStalled"/> waits
    /// (UpdateManager.Stalled). Read where that is handled, on another thread than the one that raised it, it tells a
    /// stretch that goes on from one that something has ended since.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    internal bool IsPlayerLinkStalled(ushort id) => _netServer.GetUpdateManagerForClient(id)?.Stalled == true;

    /// <summary>
    /// The players whose link the others were told is held up (see <see cref="OnClientLinkHeldUp"/>), until it is over
    /// or they leave.
    /// </summary>
    private readonly ConcurrentDictionary<ushort, byte> _heldUpTold = new();

    /// <summary>
    /// Tells every other player that the link to a player has been held up for a moment, either way (NetServer
    /// .ClientLinkHeldUpEvent): the host never knew that the line to the other player had broken, as it went on
    /// carrying what that player sent (USER 11-05, "只要能及时说出有人卡了，或者有人好像卡了就行"). The player held up
    /// is not told: their own game shows it, by the ping number and what it says once things come again.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="held">How long the link has been held up, in seconds.</param>
    private void OnClientLinkHeldUp(ushort id, double held) {
        if (!_playerData.TryGetValue(id, out var playerData) || !_heldUpTold.TryAdd(id, 0)) {
            return;
        }

        Logger.Info($"[Link] The link to ({id}, {playerData.Username}) has been held up for {held:F1}s, which the " +
                    "other players are told");
        SendLinkStatusToOthers(id, true, held);
    }

    /// <summary>
    /// Tells every other player that a hold-up of the link to a player that they were told of is over (NetServer
    /// .ClientLinkFreedEvent).
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="heldFor">How long the link was held up, in seconds.</param>
    private void OnClientLinkFreed(ushort id, double heldFor) {
        if (!_heldUpTold.TryRemove(id, out _) || !_playerData.TryGetValue(id, out var playerData)) {
            return;
        }

        Logger.Info($"[Link] The link to ({id}, {playerData.Username}) is no longer held up, after {heldFor:F1}s, " +
                    "which the other players are told");
        SendLinkStatusToOthers(id, false, heldFor);
    }

    private void SendLinkStatusToOthers(ushort id, bool stalled, double seconds) {
        foreach (var other in _playerData.Keys) {
            if (other != id) {
                _netServer.GetUpdateManagerForClient(other)?.AddLinkStatus(id, stalled, seconds);
            }
        }
    }

    /// <summary>
    /// Callback for when a player asks to be told again who and what is in the room they are in, because what was
    /// sent when they entered it never reached them.
    /// </summary>
    /// <param name="id">The ID of the player asking.</param>
    private void OnSceneResyncRequest(ushort id) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Asked to tell player with ID {id} about their room again, but they are not in mapping");

            return;
        }

        if (string.IsNullOrEmpty(playerData.CurrentScene)) {
            return;
        }

        Logger.Info(
            $"Telling ({id}, {playerData.Username}) what is in '{playerData.CurrentScene}' again, because what was " +
            "sent when they entered it never reached them"
        );

        OnClientEnterScene(playerData, true);
    }

    /// <summary>
    /// Callback method for when a player rests at a bench or dies, which respawns semi-persistent objects such as
    /// enemies. Every other player respawns them too, wherever they are, so that all players keep the same world.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    private void OnSemiPersistentReset(ushort id) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received SemiPersistentReset data, but player with ID {id} is not in mapping");
            return;
        }

        Logger.Debug($"Received SemiPersistentReset data from ({id}, {playerData.Username})");

        foreach (var otherId in _playerData.Keys) {
            if (otherId != id) {
                _netServer.GetUpdateManagerForClient(otherId)?.AddSemiPersistentResetData(id);
            }
        }
    }

    /// <summary>
    /// Callback method for when a player sends the state of an arena, or asks the scene host to start its battle. It
    /// goes to the other players in the scene of the arena.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="update">The BattleSceneUpdate packet data.</param>
    private void OnBattleSceneUpdate(ushort id, BattleSceneUpdate update) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received BattleSceneUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        update.PlayerId = id;
        SendDataInSameScene(
            id,
            RoomOf(playerData, update.SceneName),
            otherId => _netServer.GetUpdateManagerForClient(otherId)?.AddBattleSceneUpdateData(update)
        );
    }

    /// <summary>
    /// Callback method for when a player sends something that happened in a room whose gates are closed by an FSM. It
    /// goes to the other players in the scene of the room, or to all other players when the player waits for them or
    /// for a story scene that the game sets in several rooms.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="update">The BossRoomUpdate packet data.</param>
    private void OnBossRoomUpdate(ushort id, BossRoomUpdate update) {
        if (HandlePartyUpdate(id, update)) {
            return;
        }
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received BossRoomUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        update.PlayerId = id;

        if (update.Kind == BossRoomUpdateKind.BossEvents) {
            lock (_bossParty) {
                if (update.Visit != playerData.RoomsEntered || update.SceneName != playerData.CurrentScene ||
                    !_playerData.TryGetValue(update.TargetId, out var target) || target.CurrentScene != playerData.CurrentScene ||
                    !_bossParty.CanReplay(update.Fight, SeatOf(playerData)) || !_bossParty.CanReplay(update.Fight, SeatOf(target))) return;
                update.Visit = target.RoomsEntered;
                _netServer.GetUpdateManagerForClient(target.Id)?.AddBossRoomUpdateData(update);
            }
            return;
        }

        if (update.Kind is BossRoomUpdateKind.Waiting or BossRoomUpdateKind.WaitingAtStory or
            BossRoomUpdateKind.StartedStory or BossRoomUpdateKind.LeftStory or BossRoomUpdateKind.HeartEndRecord or
            BossRoomUpdateKind.HeartEndText or BossRoomUpdateKind.DebugCommand) {
            foreach (var otherId in _playerData.Keys) {
                if (otherId != id) {
                    _netServer.GetUpdateManagerForClient(otherId)?.AddBossRoomUpdateData(update);
                }
            }

            return;
        }

        SendDataInSameScene(
            id,
            RoomOf(playerData, update.SceneName),
            otherId => _netServer.GetUpdateManagerForClient(otherId)?.AddBossRoomUpdateData(update)
        );
    }

    /// <summary>
    /// Callback method for when a player sends an update of a two-player save, which goes to the player it names, or to
    /// every other player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="update">The CoopSaveUpdate packet data.</param>
    private void OnCoopSaveUpdate(ushort id, CoopSaveUpdate update) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received CoopSaveUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        if (update.Kind == CoopSaveUpdateKind.QuickSession) {
            var action = (QuickAction) update.Part;
            if (action is >= QuickAction.RequestLoad and <= QuickAction.SteelReceipt) {
                lock (_bossParty) {
                    if (_lobbyHold?.RematchSize != null) return;
                }
            }
            update.PlayerId = id;
            var fromHost = IsRoomHost(playerData);
            foreach (var target in GetCoopTargets(id, update.TargetId, update.RoomTargets)) {
                if (_playerData.TryGetValue(target, out var recipient) &&
                    QuickAuthority.MaySend(action, fromHost, IsRoomHost(recipient))) {
                    _netServer.GetUpdateManagerForClient(target)?.AddCoopSaveUpdateData(update, target);
                }
            }
            return;
        }

        if (update.Kind == CoopSaveUpdateKind.Fishing) {
            if (string.IsNullOrEmpty(playerData.CurrentScene) || update.Scene != SceneOf(playerData.CurrentScene) ||
                !Client.Save.FishingFrame.ValidRoute(update)) return;
            update.PlayerId = id;
            foreach (var target in GetCoopTargets(id, update.TargetId, update.RoomTargets)) {
                if (_playerData.TryGetValue(target, out var recipient) && recipient.CurrentScene == playerData.CurrentScene)
                    _netServer.GetUpdateManagerForClient(target)?.AddCoopSaveUpdateData(update, target);
            }
            return;
        }

        if (update.Kind == CoopSaveUpdateKind.PerfectParry) {
            if (!ServerSettings.CoopActions || !ServerSettings.CoopGuard ||
                string.IsNullOrEmpty(playerData.CurrentScene) || update.Scene != SceneOf(playerData.CurrentScene) ||
                playerData.IsSceneHost && (update.RoomTargets != null || update.TargetId == CoopTargets.Everyone)) return;
            update.PlayerId = id;
            foreach (var target in GetCoopTargets(id, update.TargetId, update.RoomTargets)) {
                if (!_playerData.TryGetValue(target, out var recipient) ||
                    recipient.CurrentScene != playerData.CurrentScene ||
                    !Client.Save.ParryEvent.Route(update.Part, playerData.IsSceneHost, recipient.IsSceneHost)) continue;
                _netServer.GetUpdateManagerForClient(target)?.AddCoopSaveUpdateData(update, target);
            }
            return;
        }

        if (update.Kind is CoopSaveUpdateKind.SilkSnare or CoopSaveUpdateKind.SilkCombo) {
            var combo = update.Kind == CoopSaveUpdateKind.SilkCombo;
            if (!ServerSettings.CoopActions || !(combo ? ServerSettings.CoopSilkCombos : ServerSettings.CoopCrossSilk) ||
                !combo && update.Part == Client.Save.SilkSnareRules.WebCapture && !ServerSettings.CoopSilkCombos ||
                string.IsNullOrEmpty(playerData.CurrentScene) || update.Scene != SceneOf(playerData.CurrentScene)) return;
            update.PlayerId = id;
            foreach (var target in GetCoopTargets(id, update.TargetId, update.RoomTargets)) {
                if (!_playerData.TryGetValue(target, out var recipient) ||
                    recipient.CurrentScene != playerData.CurrentScene ||
                    !(combo ? Client.Save.ComboWire.Route(update.Part, playerData.IsSceneHost, recipient.IsSceneHost)
                        : Client.Save.SilkSnareRules.Route(update.Part, playerData.IsSceneHost, recipient.IsSceneHost))) continue;
                _netServer.GetUpdateManagerForClient(target)?.AddCoopSaveUpdateData(update, target);
            }
            return;
        }

        if (update.Kind == CoopSaveUpdateKind.CoopGuard &&
            (!ServerSettings.CoopActions || !ServerSettings.CoopGuard ||
             !ServerSettings.CoopCrossSilk && update.PartnerKey.Length != 0 ||
             string.IsNullOrEmpty(playerData.CurrentScene) || update.Scene != SceneOf(playerData.CurrentScene) ||
             update.TargetId == id || !_playerData.TryGetValue(update.TargetId, out var guarded) ||
             guarded.CurrentScene != playerData.CurrentScene)) return;
        if ((update.Kind is CoopSaveUpdateKind.CoopAid or CoopSaveUpdateKind.CoopGuard ||
             update.Kind == CoopSaveUpdateKind.TeammateVitals && (Client.Save.CarrySignal.IsAction(update.Part) ||
                 Client.Save.TetherSignal.IsAction(update.Part) ||
                 update.Part is Client.Save.SilkSignal.Offer or Client.Save.SilkSignal.Live)) &&
            (update.RoomTargets != null || update.TargetId == CoopTargets.Everyone)) return;
        if (update.Kind is CoopSaveUpdateKind.HostSave or CoopSaveUpdateKind.WishBoardAvailability &&
            !IsRoomHost(playerData)) return;

        SceneHandoffTrace.Record("server-received", update, id, playerData.IsSceneHost);
        switch (update.Kind) {
            case CoopSaveUpdateKind.RescueOffer:
                if (update.Sequence != 0) {
                    if (!playerData.Down || playerData.RescueKey != update.Key || !ServerSettings.CoopActions ||
                        !ServerSettings.CoopCrawl) return;
                    break;
                }
                if (update.Key != 0 && update.Key <= playerData.RescueKey) break;
                playerData.RescueKey = update.Key;
                playerData.Down = true;
                break;
            case CoopSaveUpdateKind.RescueStoodUp or CoopSaveUpdateKind.RescueEnd:
                if (update.Key != 0) {
                    if (update.Key < playerData.RescueKey) break;
                    playerData.RescueKey = update.Key;
                }
                playerData.Down = false;
                if (update.Kind == CoopSaveUpdateKind.RescueStoodUp && update.Key != 0 &&
                    update.Key == playerData.PendingRescue) {
                    RestoreRescuedPlayer(playerData);
                }
                break;

            // A player who says that nobody is coming has died for good, with nobody left standing who could pull
            // them up: the game plays out their death, which brings them back at their bench
            // (CoopSave.TellNobodyIsComing). Only of the room they said it in: held up on the way, it can come along
            // with their coming into the next, which a packet has taken in first, and that room goes on
            case CoopSaveUpdateKind.RescueLost:
                if (update.Sequence == playerData.RoomsEntered && update.Scene == SceneOf(playerData.CurrentScene)) {
                    MarkDiedForGood(playerData, update);
                } else {
                    Logger.Info(
                        $"({id}, {playerData.Username}) said that nobody is coming in '{update.Scene}' (room " +
                        $"{update.Sequence}), which they have left since: they are in '{playerData.CurrentScene}' " +
                        $"(room {playerData.RoomsEntered})"
                    );
                }

                break;
        }

        update.PlayerId = id;
        var targets = GetCoopTargets(id, update.TargetId, update.RoomTargets);
        SceneHandoffTrace.Health("server-route", update, resolved: targets, host: playerData.IsSceneHost);
        foreach (var target in targets) {
            var manager = _netServer.GetUpdateManagerForClient(target);
            manager?.AddCoopSaveUpdateData(update, target);
            SceneHandoffTrace.Health(manager == null ? "server-no-manager" : "server-queued", update, recipient: target);
        }
    }

    private void OnChat(ushort id, ChatMessage message) {
        if (!_playerData.TryGetValue(id, out var player) || !ChatMessage.IsValid(message.Text)) return;
        foreach (var other in _playerData.Keys) {
            _netServer.GetUpdateManagerForClient(other)?.AddChat(player.Username, message.Text);
        }
    }

    private void OnRoomPauseRequest(ushort id, RoomPauseRequest request) {
        lock (_roomPauseLock) {
            if (!_playerData.ContainsKey(id)) return;

            var next = _roomPause.Toggle(request.ObservedRevision);
            if (next == _roomPause) return;

            _roomPause = next;
            foreach (var recipient in _playerData.Keys) {
                _netServer.GetUpdateManagerForClient(recipient)?.SetRoomPause(next);
            }
        }
    }

    /// <summary>
    /// Callback method for when a player sends a hit in a two-player save, which goes to the player it names, or to
    /// every other player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="update">The CoopHitUpdate packet data.</param>
    private void OnCoopHitUpdate(ushort id, CoopHitUpdate update) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received CoopHitUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        update.PlayerId = id;
        var targets = GetCoopTargets(id, update.TargetId, update.RoomTargets);
        SceneHandoffTrace.Health("server-route", update, resolved: targets, host: playerData.IsSceneHost);
        foreach (var target in targets) {
            var manager = _netServer.GetUpdateManagerForClient(target);
            manager?.AddCoopHitUpdateData(update, target);
            SceneHandoffTrace.Health(manager == null ? "server-no-manager" : "server-queued", update, recipient: target);
        }
    }

    /// <summary>
    /// Callback method for when a player sends a comparison of the state of the room in a two-player save, which goes
    /// to the player it names, or to every other player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="update">The CoopCheckUpdate packet data.</param>
    private void OnCoopCheckUpdate(ushort id, CoopCheckUpdate update) {
        if (!_playerData.ContainsKey(id)) {
            Logger.Warn($"Received CoopCheckUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        update.PlayerId = id;
        foreach (var target in GetCoopTargets(id, update.TargetId)) {
            _netServer.GetUpdateManagerForClient(target)?.AddCoopCheckUpdateData(update);
        }
    }

    /// <summary>
    /// The players that an update of a co-op save goes to: the player it names, unless that is the sender or nobody on
    /// the server, or every player but the sender for <see cref="CoopTargets.Everyone"/>. Each of them gets a copy of
    /// its own, which the update managers make as they add it.
    /// </summary>
    /// <param name="id">The ID of the player who sent the update.</param>
    /// <param name="targetId">The target that the update names.</param>
    /// <param name="roomTargets">The explicit room recipients, if present.</param>
    /// <returns>The IDs of the players to send it to.</returns>
    private List<ushort> GetCoopTargets(ushort id, ushort targetId, ushort[]? roomTargets = null) =>
        CoopTargets.Resolve(_playerData, id, targetId, roomTargets);

    private void SendPlayerSettings(ServerPlayerData playerData) {
        var version = ++_settingVersion;
        foreach (var otherId in _playerData.Keys) {
            if (otherId == playerData.Id) continue;
            _netServer.GetUpdateManagerForClient(otherId)?.AddOtherPlayerSettingUpdateData(
                playerData.Id,
                version,
                playerData.Skin,
                playerData.CrestType
            );
        }
    }

    /// <summary>
    /// Callback method for when the server is shut down.
    /// </summary>
    private void OnServerShutdown() {
        ClearRoom();

        try {
            ServerShutdownEvent?.Invoke();
        } catch (Exception e) {
            Logger.Error($"Exception thrown while invoking ServerShutdown event:\n{e}");
        }
    }

    /// <summary>
    /// Method for handling a login request for a new client.
    /// </summary>
    /// <param name="netServerClient">The net server client that tries to connect.</param>
    /// <param name="clientInfo">The information from the client.</param>
    /// <param name="serverInfo">The server info instance to modify based on whether the client should be accepted
    /// or not.</param>
    private void OnConnectionRequest(NetServerClient netServerClient, ClientInfo clientInfo, ServerInfo serverInfo) {
        if (!_netServer.IsCurrent(netServerClient)) return;
        var clientDisplayString = netServerClient.TransportClient.ToDisplayString();
        Logger.Info($"Received connection request from {clientDisplayString}, username: {clientInfo.Username}");

        // Get the unique identifier (IP address for UDP, Steam ID for Steam clients)
        var uniqueIdentifier = netServerClient.TransportClient.GetUniqueIdentifier();

        // Check whether the username is valid
        if (clientInfo.Username.Length > MaxUsernameLength) {
            Logger.Debug("  Client has username that is too long, rejected connection");

            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage = "Invalid username";
            return;
        }

        foreach (var character in clientInfo.Username) {
            if (!char.IsLetterOrDigit(character)) {
                Logger.Debug("  Client has invalid characters in username, rejected connection");

                serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
                serverInfo.ConnectionRejectedMessage = "Invalid username";
                return;
            }
        }

        var joiningVersion = clientInfo.HandshakeVersion;
        if (joiningVersion != ModVersion.HandshakeVersion) {
            Logger.Info(
                $"  Client runs mod version {joiningVersion ?? "(unversioned)"}, this host runs " +
                $"{ModVersion.HandshakeVersion}, rejected connection"
            );

            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage = ModVersion.RejectionForJoining(joiningVersion);
            return;
        }

        // If this is the same player reconnecting, clear the old session before we evaluate username collisions
        ReplaceExistingSessionIfPresent(netServerClient, clientInfo, uniqueIdentifier);

        // Check whether the username is not already in use
        foreach (var existingPlayerData in ConnectedPlayers()) {
            if (existingPlayerData.Disconnecting) continue;
            if (existingPlayerData.Username.ToLower().Equals(clientInfo.Username.ToLower())) {
                Logger.Debug("  Client username is already in use, rejected connection");

                serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
                serverInfo.ConnectionRejectedMessage = "Username already in use";
                return;
            }
        }

        Logger.Debug("  Accepting client connection, preparing server info");

        // Finally after all the checks, the client is accepted, and we note that in the server info
        serverInfo.ConnectionResult = ServerConnectionResult.Accepted;
        serverInfo.HandshakeVersion = ModVersion.HandshakeVersion;

        serverInfo.ServerSettingsUpdate = new ServerSettingsUpdate {
            ServerSettings = InternalServerSettings
        };

        var playerData = new ServerPlayerData(
            netServerClient.Id,
            uniqueIdentifier,
            clientInfo.Username,
            clientInfo.AuthKey
        ) { ConnectionToken = netServerClient.ConnectionToken };
        lock (_bossParty) {
            if (!_netServer.IsCurrent(netServerClient)) return;
            if (BossLobbyClosed) {
                serverInfo.WaitingForBoss = true;
                serverInfo.PlayerInfos = [];
                netServerClient.WaitingForBoss = true;
                _waitingForBoss[playerData.Id] = new WaitingPlayer(playerData, netServerClient, serverInfo);
                return;
            }
            AdmitPlayer(playerData, serverInfo);
        }
    }

    private void AdmitPlayer(ServerPlayerData playerData, ServerInfo serverInfo) {
        // Construct the player info to send to the new client in the server info
        var playerInfo = new List<ServerInfo.PlayerInfo>();

        foreach (var (otherId, otherPd) in _playerData) {
            if (otherId == playerData.Id || otherPd.Disconnecting) {
                continue;
            }

            playerInfo.Add(
                new ServerInfo.PlayerInfo {
                    Id = otherId,
                    Username = otherPd.Username,
                    Skin = otherPd.Skin,
                    CrestType = otherPd.CrestType,
                    SaveKey = AuthUtil.GetSaveKey(otherPd.AuthKey),
                    Room = SceneOf(otherPd.CurrentScene)
                }
            );

            // Send to the other players that this client has just connected
            _netServer.GetUpdateManagerForClient(otherId)?.AddPlayerConnectData(
                playerData.Id,
                playerData.Username,
                AuthUtil.GetSaveKey(playerData.AuthKey)
            );
        }

        serverInfo.PlayerInfos = playerInfo;

        lock (_roomPauseLock) {
            _playerData[playerData.Id] = playerData;
            _netServer.GetUpdateManagerForClient(playerData.Id)?.SetRoomPause(_roomPause);
        }

        SendMapIconsToJoiner(playerData.Id);

        try {
            PlayerConnectEvent?.Invoke(playerData);
        } catch (Exception e) {
            Logger.Error($"Exception thrown while invoking PlayerConnect event:\n{e}");
        }
    }

    /// <summary>
    /// If the connecting client matches an active player identity, disconnect the old session so the new
    /// transport can take over cleanly.
    /// </summary>
    /// <param name="netServerClient">The connecting net server client.</param>
    /// <param name="clientInfo">The connection info for the new session.</param>
    /// <param name="uniqueIdentifier">The transport-level unique identifier for the new session.</param>
    private void ReplaceExistingSessionIfPresent(
        NetServerClient netServerClient,
        ClientInfo clientInfo,
        string uniqueIdentifier
    ) {
        var existingPlayer = ConnectedPlayers().FirstOrDefault(playerData =>
            !playerData.Disconnecting && playerData.Id != netServerClient.Id
            && (string.Equals(playerData.UniqueClientIdentifier, uniqueIdentifier, StringComparison.OrdinalIgnoreCase)
                || string.Equals(playerData.AuthKey, clientInfo.AuthKey, StringComparison.OrdinalIgnoreCase))
        );

        if (existingPlayer is null)
            return;

        Logger.Warn(
            $"Replacing existing session for player '{existingPlayer.Username}' " +
            $"(ID {existingPlayer.Id}) with new connection from {uniqueIdentifier}"
        );

        ProcessPlayerDisconnect(existingPlayer.Id);
    }

    /// <summary>
    /// Callback method for when a client times out.
    /// </summary>
    /// <param name="client">The connection that timed out.</param>
    private void OnClientTimeout(NetServerClient client) {
        ProcessPlayerDisconnect(client.Id, client);
    }

    /// <summary>
    /// Execute a given action by passing the ID of each player that is in the same scene as the given
    /// scene name except for the source ID.
    /// </summary>
    /// <param name="sourceId">The ID of the source player.</param>
    /// <param name="sceneName">The name of the scene to send to.</param>
    /// <param name="dataAction">The action to execute with each ID.</param>
    private void SendDataInSameScene(ushort sourceId, string sceneName, Action<ushort> dataAction) {
        foreach (var idPlayerDataPair in _playerData) {
            // Skip sending to same ID
            if (idPlayerDataPair.Key == sourceId) {
                continue;
            }

            var otherPd = idPlayerDataPair.Value;

            // Skip sending to players not in the same scene
            if (!string.Equals(otherPd.CurrentScene, sceneName)) {
                continue;
            }

            dataAction(idPlayerDataPair.Key);
        }
    }

    /// <summary>
    /// Callback method for when a player setting update is received from a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="playerSettingUpdate">The <see cref="ServerPlayerSettingUpdate"/> packet data.</param>
    private void OnPlayerSettingUpdate(ushort id, ServerPlayerSettingUpdate playerSettingUpdate) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received a setting update, but player with ID {id} is not in mapping");
            return;
        }

        // Each update says all of the player's settings, numbered: one that was lost and came again may arrive after a
        // newer one, which said all of it already
        if (playerData.SettingUpdateTaken is { } taken && (short) (playerSettingUpdate.Version - taken) <= 0) {
            return;
        }

        playerData.SettingUpdateTaken = playerSettingUpdate.Version;

        var skin = playerSettingUpdate.Skin;
        var crestType = playerSettingUpdate.CrestType ?? playerData.CrestType;
        if (playerData.Skin == skin && playerData.CrestType == crestType) {
            return;
        }

        if (playerData.Skin != skin) {
            Logger.Info(
                $"Player ({id}, {playerData.Username}) wears: " +
                (skin.Length == 0 ? "the game's own look" : skin.Replace('\n', ';'))
            );
            playerData.Skin = skin;
        }

        if (playerData.CrestType != crestType) {
            Logger.Info(
                $"Received crest update for player: ({id}, {playerData.Username}), " +
                $"from '{playerData.CrestType}' to '{crestType}'"
            );

            playerData.CrestType = crestType;
        }

        SendPlayerSettings(playerData);
    }

    #endregion
}
