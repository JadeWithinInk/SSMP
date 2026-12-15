using System;
using System.Collections.Generic;
using System.Reflection;
using MonoMod.RuntimeDetour;
using SSMP.Animation.Effects;
using SSMP.Animation.Effects.Tools;
using SSMP.Api.Client;
using SSMP.Fsm;
using SSMP.Game.Client.Skin;
using SSMP.Game.Settings;
using SSMP.Hooks;
using SSMP.Internals;
using SSMP.Networking.Client;
using SSMP.Ui;
using SSMP.Util;
using TMProOld;
using UnityEngine;
using Logger = SSMP.Logging.Logger;
using Math_Vector2 = SSMP.Math.Vector2;
using Object = UnityEngine.Object;

namespace SSMP.Game.Client;

/// <summary>
/// Class that manages player objects, spawning and recycling thereof.
/// </summary>
internal class PlayerManager : IPlayerManager {
    /// <summary>
    /// The name of the game object for the player container prefab.
    /// </summary>
    private const string PlayerContainerPrefabName = "Player Container Prefab";

    /// <summary>
    /// The name of the game object for the player object prefab.
    /// </summary>
    internal const string PlayerObjectPrefabName = "Player Prefab";

    /// <summary>
    /// The depth that the character of another player is drawn at. The camera orders sprites by depth alone and draws
    /// the nearer one on top, and the game holds its own hero at 0.004 every frame, so at the depth of 0 that the
    /// positions of other players come in at, their character was drawn over the player's own. Just behind the hero,
    /// it keeps the place among everything else in the room that the other player's own hero has in their game.
    /// </summary>
    private const float PlayerObjectDepth = 0.0041f;

    /// <summary>
    /// The name (and prefix) of the game object for player containers.
    /// </summary>
    internal const string PlayerContainerName = "Player Container";

    /// <summary>
    /// The name of the game object for the username of players.
    /// </summary>
    private const string UsernameObjectName = "Username";

    /// <summary>
    /// The initial size of the pool of player container objects to be pre-instantiated.
    /// </summary>
    private const ushort InitialPoolSize = 64;

    /// <summary>
    /// The current server settings.
    /// </summary>
    private readonly ServerSettings _serverSettings;

    /// <summary>
    /// The net client for accessing average RTT.
    /// </summary>
    private readonly NetClient _netClient;

    private readonly Dictionary<GameObject, Dictionary<object, object>> _figureCopies = new();

    /// <summary>
    /// Reference to the client player data dictionary (<see cref="ClientManager._playerData"/>)
    /// from <see cref="ClientManager"/>.
    /// </summary>
    private readonly Dictionary<ushort, ClientPlayerData> _playerData;

    /// <summary>
    /// The player container prefab GameObject.
    /// </summary>
    private GameObject? _playerContainerPrefab;

    /// <summary>
    /// A queue of pre-instantiated players that will be used when spawning a player.
    /// </summary>
    private readonly Queue<GameObject> _inactivePlayers;

    /// <summary>
    /// The collection of active players spawned from and not in the player pool.
    /// </summary>
    private readonly Dictionary<ushort, (GameObject Container, PredictiveInterpolation Interpolation)> _activePlayers;

    /// <inheritdoc/>
    public Team LocalPlayerTeam { get; private set; } = Team.None;

    /// <summary>
    /// Event for when the local player's team changes after being received from the server.
    /// </summary>
    public event Action<Team>? LocalPlayerTeamChangeEvent;

    /// <summary>
    /// Event for when any player's team changes after being received from the server.
    /// </summary>
    public event Action<IClientPlayer, Team>? PlayerTeamChangeEvent;

    public PlayerManager(
        ServerSettings serverSettings,
        Settings.ModSettings modSettings,
        NetClient netClient,
        Dictionary<ushort, ClientPlayerData> playerData
    ) {
        _serverSettings = serverSettings;
        _netClient = netClient;

        _playerData = playerData;
        CloakColours.Start(modSettings, playerData);

        _inactivePlayers = new Queue<GameObject>();
        _activePlayers = new();
    }

    /// <summary>
    /// Register the relevant hooks for player-related operations.
    /// </summary>
    public void RegisterHooks() {
        CustomHooks.HeroControllerStartAction += HeroControllerOnStart;
        if (_afterPackets != null) {
            Object.Destroy(_afterPackets);
        }

        _afterPackets = MonoBehaviourUtil.Instance.gameObject.AddComponent<AfterPackets>();
        _afterPackets.Run(OnUpdate);

        var updateTint = typeof(CharacterTint).GetMethod(
            "UpdateTint",
            BindingFlags.Instance | BindingFlags.NonPublic,
            null,
            [typeof(bool)],
            null
        );
        if (updateTint == null) {
            Logger.Error("Could not find how the game tints characters, so other players keep their own colours");
        } else {
            _updateTintHook = new Hook(updateTint, (Action<UpdateTintMethod, CharacterTint, bool>) OnUpdateTint);
        }
    }

    /// <summary>
    /// Deregister the relevant hooks for player-related operations.
    /// </summary>
    public void DeregisterHooks() {
        CustomHooks.HeroControllerStartAction -= HeroControllerOnStart;
        if (_afterPackets != null) {
            Object.Destroy(_afterPackets);
            _afterPackets = null;
        }

        _updateTintHook?.Dispose();
        _updateTintHook = null;
    }

    /// <summary>
    /// What moves the characters of the other players on in every frame, or null while nothing does.
    /// </summary>
    private AfterPackets? _afterPackets;

    /// <summary>
    /// Runs in every frame after the positions that came in are handled (ThreadUtil), so that a position moves its
    /// character in the frame it came in. Neither ThreadUtil nor MonoBehaviourUtil says when in the frame it runs, and
    /// MonoBehaviourUtil, which this used to run from, is made first: where it also ran first, a character took up
    /// each position a frame late.
    /// </summary>
    [DefaultExecutionOrder(100)]
    private sealed class AfterPackets : MonoBehaviour {
        private TimedEvent.Handler? _step;

        public void Run(Action step) => _step = new TimedEvent.Handler(step, TimedEvent.Describe(step));

        private void Update() {
            try {
                _step?.Action();
            } catch (Exception e) {
                _step!.SayItFailed(e);
            }
        }
    }

    /// <summary>
    /// The hook that notices the game changing the tint of the player's own character.
    /// </summary>
    private Hook? _updateTintHook;

    /// <summary>
    /// The method that the game changes the tint of a character with, at once or fading to it.
    /// </summary>
    private delegate void UpdateTintMethod(CharacterTint self, bool instant);

    /// <summary>
    /// Gives the characters of other players the tint that the room has just given the player's own character.
    ///
    /// Parts of some rooms tint every character in them, and find what walks in by its collider. The collider of the
    /// character of another player is on a layer they cannot see, kept there so that traps and plates do not go off for
    /// it, so it stood in its own colours, lighter than the player's own character right beside it. It now takes the
    /// tint whenever the game changes the player's own, with the game's own fade, as the two mostly stand in the same
    /// part of a room. The ones waiting in the pool take it at once, so that one taken out for a player who walks in
    /// comes with the tint of the room as it is now.
    /// </summary>
    private void OnUpdateTint(UpdateTintMethod orig, CharacterTint self, bool instant) {
        orig(self, instant);

        var hero = HeroController.SilentInstance;
        if (hero == null || self.gameObject != hero.gameObject) {
            return;
        }

        foreach (var player in _activePlayers.Values) {
            TintLikeTheHero(player.Container);
        }

        foreach (var container in _inactivePlayers) {
            TintLikeTheHero(container);
        }

        void TintLikeTheHero(GameObject container) {
            var tint = container == null ? null : container.GetComponentInChildren<CharacterTint>(true);
            if (tint != null) {
                // A fade runs on the object of the character, which cannot run anything while it is switched off
                orig(tint, instant || !tint.isActiveAndEnabled);
            }
        }
    }

    /// <summary>
    /// Callback method for when the HeroController starts so we can create the player pool.
    /// </summary>
    private void HeroControllerOnStart() {
        TryCreatePlayerPool();
    }

    /// <summary>
    /// Called every Unity update for updating interpolations of players.
    /// </summary>
    private void OnUpdate() {
        foreach (var (_, interpolation) in _activePlayers.Values) {
            if (interpolation != null) {
                // Tell the interpolator what the current ping is, so it can pick
                // a smoothing tier (LAN / Excellent / Good / Fair / Poor).
                interpolation.AdaptToRTT(_netClient.UpdateManager.AverageRtt);
                interpolation.ManualUpdate(Time.deltaTime);
            }
        }
    }

    /// <summary>
    /// Try to create the initial pool of player objects if it hasn't been created yet.
    /// </summary>
    private void TryCreatePlayerPool() {
        if (_playerContainerPrefab) {
            return;
        }

        // Create a player container prefab, used to spawn players
        _playerContainerPrefab = new GameObject(PlayerContainerPrefabName);

        _playerContainerPrefab.AddComponent<PredictiveInterpolation>();

        var playerPrefab = new GameObject(
            PlayerObjectPrefabName,
            typeof(BoxCollider2D),
            typeof(MeshFilter),
            typeof(MeshRenderer),
            typeof(tk2dSprite),
            typeof(tk2dSpriteAnimator),
            typeof(Rigidbody2D),
            typeof(CoroutineCancelComponent),
            typeof(CharacterTint)
        );

        playerPrefab.transform.SetParent(_playerContainerPrefab.transform);
        playerPrefab.transform.localPosition = new Vector3(0f, 0f, PlayerObjectDepth);

        // Now we need to copy over a lot of variables from the local player object
        var localPlayerObject = HeroController.instance.gameObject;

        // Obtain colliders from both objects
        var collider = playerPrefab.GetComponent<BoxCollider2D>();
        // We're not using the fact that Hornet has a BoxCollider as opposed to any other collider
        var localCollider = localPlayerObject.GetComponent<Collider2D>();

        collider.isTrigger = true;
        collider.offset = localCollider.offset;
        collider.size = localCollider is BoxCollider2D localBoxCollider
            ? localBoxCollider.size
            : localCollider.bounds.size;
        collider.enabled = true;

        // Set Rigidbody properties
        var rigidbody = playerPrefab.GetComponent<Rigidbody2D>();
        rigidbody.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rigidbody.gravityScale = 0f;
        rigidbody.bodyType = RigidbodyType2D.Kinematic;
        rigidbody.simulated = true;

        // Set up sprite flash. Must be deactivated beforehand to fill properties in awake
        playerPrefab.SetActive(false);
        var flash = playerPrefab.AddComponent<SpriteFlash>();
        flash.parents = [];
        flash.children = [];

        // Add some extra gameObjects related to animation effects
        new GameObject("Attacks").transform.SetParent(playerPrefab.transform);
        new GameObject("Bind Effects").transform.SetParent(playerPrefab.transform);
        new GameObject("Effects").transform.SetParent(playerPrefab.transform);
        new GameObject("Charm Effects").transform.SetParent(playerPrefab.transform);
        new GameObject("Special Attacks").transform.SetParent(playerPrefab.transform);
        new GameObject("Tool Effects").transform.SetParent(playerPrefab.transform);

        // The name goes at the depth of the character it hangs over, for the same reason: the name over the player's
        // own head is held at the depth of the hero, and the name of another player at 0 was drawn over it
        var usernameObject = CreateUsername(_playerContainerPrefab);
        usernameObject.transform.localPosition += new Vector3(0f, 0f, PlayerObjectDepth);

        _playerContainerPrefab.SetActive(false);
        Object.DontDestroyOnLoad(_playerContainerPrefab);

        // Instantiate all the player objects for the pool
        for (ushort i = 0; i < InitialPoolSize; i++) {
            _inactivePlayers.Enqueue(CreateNewPlayerContainer());
        }
    }

    /// <summary>
    /// Create a new player container object from the <see cref="_playerContainerPrefab"/> prefab.
    /// </summary>
    /// <returns>A new GameObject representing the player container.</returns>
    private GameObject CreateNewPlayerContainer() {
        var playerContainer = Object.Instantiate(_playerContainerPrefab);
        if (playerContainer == null) {
            throw new Exception("Could not create new player container, instantiation failed");
        }

        Object.DontDestroyOnLoad(playerContainer);
        playerContainer.name = PlayerContainerName;

        var playerObj = playerContainer.FindGameObjectInChildren(PlayerObjectPrefabName);
        if (playerObj == null) {
            throw new Exception("Player object could not be found in instantiated player container");
        }

        MakeUniqueSpriteAnimator(playerObj);

        return playerContainer;
    }

    /// <summary>
    /// Update the position of a player with the given position.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="position">The new position of the player.</param>
    /// <param name="velocity">How fast the player goes there, in units a second.</param>
    /// <param name="sequence">The sequence number of the packet it arrived in.</param>
    public void UpdatePosition(ushort id, Math_Vector2 position, Math_Vector2 velocity, ushort sequence) {
        if (!_playerData.TryGetValue(id, out var playerData) || !playerData.IsInLocalScene) {
            return;
        }

        // An older position arriving after a newer one is thrown away, or the player is put back over ground they
        // have already covered
        if (!playerData.PositionSequence.Accepts(sequence, out _)) {
            return;
        }

        if (_activePlayers.TryGetValue(id, out var player) &&
            ReferenceEquals(player.Container, playerData.PlayerContainer) && player.Interpolation != null) {
            player.Interpolation.SetNewPosition(
                new Vector3(position.X, position.Y), new Vector3(velocity.X, velocity.Y)
            );
        }
    }

    /// <summary>
    /// Update the scale of a player with the given boolean.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="scale">The new scale as a boolean, true indicating an X scale of 1,
    /// false indicating an X scale of -1.</param>
    public void UpdateScale(ushort id, bool scale) {
        if (!_playerData.TryGetValue(id, out var playerData) || !playerData.IsInLocalScene) {
            return;
        }

        var playerObject = playerData.PlayerObject;
        if (playerObject == null) {
            Logger.Warn("Could not update scale of player, because player object is null");
            return;
        }

        SetPlayerObjectBoolScale(playerObject, scale);
    }

    /// <summary>
    /// Sets the scale of a player object from a boolean.
    /// </summary>
    /// <param name="playerObject">The GameObject representing the player.</param>
    /// <param name="scale">The new scale as a boolean, true indicating a X scale of 1,
    /// false indicating an X scale of -1.</param>
    private void SetPlayerObjectBoolScale(GameObject playerObject, bool scale) {
        if (!playerObject) {
            return;
        }

        var transform = playerObject.transform;
        var localScale = transform.localScale;
        var currentScaleX = localScale.x;

        if (currentScaleX > 0 != scale) {
            transform.localScale = new Vector3(
                currentScaleX * -1,
                localScale.y,
                localScale.z
            );
        }
    }

    /// <summary>
    /// Get the player object given the player ID.
    /// </summary>
    /// <param name="id">The player ID.</param>
    /// <returns>The GameObject for the player.</returns>
    public GameObject? GetPlayerObject(ushort id) {
        if (!_playerData.TryGetValue(id, out var playerData) || !playerData.IsInLocalScene) {
            Logger.Debug($"Tried to get the player data that does not exists for ID {id}");
            return null;
        }

        return playerData.PlayerObject;
    }

    /// <summary>
    /// Callback method for when the local user disconnects. Will reset all player related things
    /// to their default values.
    /// </summary>
    public void OnDisconnect() {
        // Reset the local player's team
        LocalPlayerTeam = Team.None;

        PlayerTargetRegistry.ClearRemotePlayers();
        NeedolinCoop.ClearRemotePerformers();

        // Clear all players
        RecycleAllPlayers();

        // Remove name
        RemoveNameFromLocalPlayer();
    }

    /// <summary>
    /// Recycle the player container of the player with the given ID back into the queue.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    public void RecyclePlayer(ushort id) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Debug($"Tried to recycle player that does not exists for ID {id}");
            return;
        }

        RecyclePlayerByData(playerData);
    }

    /// <summary>
    /// Recycle the player container of the player with the given player data.
    /// </summary>
    /// <param name="playerData">The player data of the player.</param>
    private void RecyclePlayerByData(ClientPlayerData playerData) {
        PlayerTargetRegistry.UnregisterRemotePlayer(playerData.PlayerObject);
        NeedolinCoop.RemoveRemotePerformer(playerData.PlayerObject);

        // First reset the player
        ResetPlayer(playerData);

        // Remove the player container from the player data
        playerData.PlayerContainer = null;

        // Find the player container in the active containers if it exists
        if (!_activePlayers.TryGetValue(playerData.Id, out var player)) {
            return;
        }

        var container = player.Container;
        container.SetActive(false);
        container.name = PlayerContainerName;

        _activePlayers.Remove(playerData.Id);
        _inactivePlayers.Enqueue(container);
    }

    /// <summary>
    /// Recycle all existing players. <seealso cref="RecyclePlayer"/>
    /// </summary>
    public void RecycleAllPlayers() {
        foreach (var id in _playerData.Keys) {
            // Recycle player
            RecyclePlayer(id);
        }
    }

    /// <summary>
    /// Reset the player with the given player data.
    /// </summary>
    /// <param name="playerData">The player data of the player.</param>
    private void ResetPlayer(ClientPlayerData playerData) {
        var container = playerData.PlayerContainer;
        if (!container) {
            return;
        }

        ResetPlayerContainer(container);
    }

    /// <summary>
    /// Reset the given player container by removing all game objects not inherent to it.
    /// </summary>
    /// <param name="playerContainer">The game object representing the player container.</param>
    private void ResetPlayerContainer(GameObject playerContainer) {
        // Destroy all descendants and components that weren't originally on the container object
        foreach (Transform child in playerContainer.transform) {
            if (child.name != PlayerObjectPrefabName) {
                continue;
            }

            // The copied parts of the hero and the look of the player's needle stay, and must not show on whoever
            // the character is used for next, and the things that the player's tools left in the room are gone with
            // the room
            HeroHidden.Reset(child.gameObject);
            HeroRoomFigure.Reset(child.gameObject);
            CloakRenderer.SetRemote(child.gameObject, null);
            HeroChildEffects.ResetCopies(child.gameObject);
            PartsByClips.Reset(child.gameObject);
            HeroChildParticles.ResetCopies(child.gameObject);
            HeroDust.Reset(child.gameObject);
            HeroHarpoon.Reset(child.gameObject);
            Linecaster.Reset(child.gameObject);
            HeroHit.Reset(child.gameObject);
            ImbuedNail.Stop(child.gameObject);
            WispLantern.Stop(child.gameObject);
            ThrownTool.RemoveCopies(child.gameObject);

            foreach (Transform grandChild in child) {
                if (grandChild.name is "Attacks" or "Effects" or "Spells") {
                    // Remove all grandchildren from the player prefab's children; there should be none
                    foreach (Transform greatGrandChild in grandChild) {
                        Logger.Debug(
                            $"Destroying child of {grandChild.name}: {greatGrandChild.name}, type: {greatGrandChild.GetType()}"
                        );
                        Object.Destroy(greatGrandChild.gameObject);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Spawn a new player object with the given data.
    /// </summary>
    /// <param name="playerData">The client player data for the player.</param>
    /// <param name="position">The Vector2 denoting the position of the player.</param>
    /// <param name="scale">The boolean representing the scale of the player.</param>
    public void SpawnPlayer(
        ClientPlayerData playerData,
        Math_Vector2 position,
        bool scale
    ) {
        // First recycle the player by player data if they have an active container
        RecyclePlayerByData(playerData);

        var playerContainer =
            // Create a new player container
            _inactivePlayers.Count <= 0
                ? CreateNewPlayerContainer()
                :
                // Dequeue a player container from the inactive players
                _inactivePlayers.Dequeue();

        playerContainer.name = $"{PlayerContainerName} {playerData.Id}";

        var interpolation = playerContainer.GetComponent<PredictiveInterpolation>();
        _activePlayers[playerData.Id] = (playerContainer, interpolation);

        playerContainer.transform.SetPosition2D(position.X, position.Y);

        var playerObject = playerContainer.FindGameObjectInChildren(PlayerObjectPrefabName);
        if (playerObject == null) {
            throw new Exception("Player object could not be found in player container while spawning player");
        }

        SetPlayerObjectBoolScale(playerObject, scale);

        // How the character moves here goes in the log where nobody steers it (see MoveWatch), set before it comes on,
        // as going off forgets it
        interpolation.Moves = new MoveWatch.FigureMoves(playerData.Username);

        // Set container and children active
        playerContainer.SetActive(true);
        playerContainer.SetActiveChildren(true);

        var cloakRgb = playerData.Look.VisibleCloakRgb(_serverSettings.AllowSkins);
        AddNameToPlayer(playerContainer, playerData.Username, cloakRgb);
        CloakRenderer.SetRemote(playerObject, cloakRgb);

        // Store the player data
        playerData.PlayerContainer = playerContainer;
        playerData.PlayerObject = playerObject;

        // Ignore collisions between local player and remote player
        if (HeroController.instance != null) {
            var localColliders = HeroController.instance.GetComponentsInChildren<Collider2D>(true);
            var remoteColliders = playerContainer.GetComponentsInChildren<Collider2D>(true);
            foreach (var localCol in localColliders) {
                foreach (var remoteCol in remoteColliders) {
                    if (localCol != null && remoteCol != null) {
                        Physics2D.IgnoreCollision(localCol, remoteCol, true);
                    }
                }
            }
        }

        PlayerTargetRegistry.RegisterRemotePlayer(playerObject);
    }

    /// <summary>
    /// Give each player independent animation materials.
    /// </summary>
    /// <param name="playerObject">The player object with the sprite animator component.</param>
    private void MakeUniqueSpriteAnimator(GameObject playerObject) {
        var localPlayer = HeroController.instance;
        // Copy over mesh filter variables
        var meshFilter = playerObject.GetComponent<MeshFilter>();
        var mesh = meshFilter.mesh;
        var localMesh = localPlayer.GetComponent<MeshFilter>().sharedMesh;

        mesh.vertices = localMesh.vertices;
        mesh.normals = localMesh.normals;
        mesh.uv = localMesh.uv;
        mesh.triangles = localMesh.triangles;
        mesh.tangents = localMesh.tangents;

        // Copy mesh renderer material
        var meshRenderer = playerObject.GetComponent<MeshRenderer>();
        meshRenderer.material = new Material(localPlayer.GetComponent<MeshRenderer>().material);

        var copies = _figureCopies[playerObject] = new Dictionary<object, object>();
        var library = localPlayer.GetComponent<tk2dSpriteAnimator>().Library;
        playerObject.GetComponent<tk2dSpriteAnimator>().Library =
            CopyUtil.SmartCopySpriteAnimation(library, playerObject, copies);
    }

    public tk2dSpriteAnimationClip FigureClip(
        GameObject playerObject,
        tk2dSpriteAnimation library,
        tk2dSpriteAnimationClip clip
    ) {
        if (!_figureCopies.TryGetValue(playerObject, out var copies)) {
            return clip;
        }

        if (!copies.ContainsKey(clip) && !copies.ContainsKey(library)) {
            try {
                copies[library] = CopyUtil.SmartCopySpriteAnimation(library, playerObject, copies);
            } catch (Exception e) {
                copies[library] = library;
                Logger.Warn($"Could not copy the crest library '{library.name}': {e.Message}");
            }
        }

        return copies.TryGetValue(clip, out var own) ? (tk2dSpriteAnimationClip) own : clip;
    }

    /// <summary>
    /// The character of another player that a part of the world belongs to: the first character from it upwards, or
    /// null for a part of none.
    /// </summary>
    /// <param name="part">The part.</param>
    public GameObject? CharacterOf(Transform part) {
        for (var current = part; current != null; current = current.parent) {
            if (_figureCopies.ContainsKey(current.gameObject)) {
                return current.gameObject;
            }
        }

        return null;
    }

    public void AddNameToPlayer(GameObject playerContainer, string name, int? cloakRgb) {
        // Create a name object to set the username to, slightly above the player object
        var nameObject = playerContainer.FindGameObjectInChildren(UsernameObjectName);

        if (!nameObject) {
            nameObject = CreateUsername(playerContainer);
        }

        var textMeshObject = nameObject.GetComponent<TextMeshPro>();
        if (textMeshObject == null) {
            textMeshObject = nameObject.AddComponent<TextMeshPro>();
        }

        SetUsername(textMeshObject, name, cloakRgb);
        nameObject.SetActive(_serverSettings.DisplayNames);
    }

    internal static void SetUsername(TextMeshPro text, string name, int? cloakRgb) {
        var drawn = name.ToUpper();
        text.font = Ui.Resources.FontManager.PickInGameNameFont(drawn);
        text.richText = false;
        text.text = drawn;
        text.outlineWidth = 0.2f;
        text.outlineColor = Color.black;
        text.color = CloakColours.Highlight(cloakRgb);
    }

    /// <summary>
    /// Callback method for when a player team update is received.
    /// </summary>
    /// <param name="self">Whether this update is for the local player.</param>
    /// <param name="team">The new team of the player.</param>
    /// <param name="playerId">The ID of the player that has updated their team if <paramref name="self"/> is true.
    /// </param>
    public void OnPlayerTeamUpdate(bool self, Team team, ushort playerId = 0) {
        if (self) {
            Logger.Debug($"Received PlayerTeamUpdate for local player: {Enum.GetName(typeof(Team), team)}");

            UpdateLocalPlayerTeam(team);
            return;
        }

        Logger.Debug($"Received PlayerTeamUpdate for ID: {playerId}, team: {Enum.GetName(typeof(Team), team)}");

        UpdatePlayerTeam(playerId, team);
    }

    /// <summary>
    /// Reset all teams to None.
    /// </summary>
    public void ResetAllTeams() {
        UpdateLocalPlayerTeam(Team.None);

        foreach (var id in _playerData.Keys) {
            UpdatePlayerTeam(id, Team.None);
        }
    }

    /// <summary>
    /// Update the team of a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="team">The team that the player should have.</param>
    private void UpdatePlayerTeam(ushort id, Team team) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Debug($"Tried to update team for ID {id} while player data did not exists");
            return;
        }

        // Store the old team for invoking the event later
        var oldTeam = playerData.Team;

        // Update the team in the player data
        playerData.Team = team;

        if (!playerData.IsInLocalScene || playerData.PlayerContainer == null) {
            return;
        }

        if (oldTeam != team) {
            PlayerTeamChangeEvent?.Invoke(playerData, team);
        }
    }

    /// <summary>
    /// Update the team for the local player.
    /// </summary>
    /// <param name="team">The new team of the local player.</param>
    private void UpdateLocalPlayerTeam(Team team) {
        var oldTeam = LocalPlayerTeam;
        LocalPlayerTeam = team;

        if (oldTeam != team) {
            LocalPlayerTeamChangeEvent?.Invoke(team);
        }
    }

    /// <summary>
    /// Get the team of a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <returns>The team of the player.</returns>
    public Team GetPlayerTeam(ushort id) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            return Team.None;
        }

        return playerData.Team;
    }

    /// <summary>
    /// Get the type of crest of a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <returns>The crest type of the player.</returns>
    public CrestType GetPlayerCrestType(ushort id) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            return CrestType.Hunter;
        }

        return playerData.CrestType;
    }

    private void RefreshCloak(ClientPlayerData player) {
        if (!player.IsInLocalScene || player.PlayerObject == null || player.PlayerContainer == null) {
            return;
        }

        var cloakRgb = player.Look.VisibleCloakRgb(_serverSettings.AllowSkins);
        CloakRenderer.SetRemote(player.PlayerObject, cloakRgb);
        SetNameColour(player.PlayerContainer, CloakColours.Highlight(cloakRgb));
    }

    public void OnPlayerSkinUpdate(ushort playerId, string skin) {
        if (_playerData.TryGetValue(playerId, out var player)) {
            player.Skin = skin;
            RefreshCloak(player);
        }
    }

    public void OnSkinsAllowedChanged() {
        foreach (var player in _playerData.Values) {
            RefreshCloak(player);
        }
    }

    public void RedrawOwnName() {
        var hero = HeroController.UnsafeInstance;
        if (hero != null) {
            SetNameColour(hero.gameObject, CloakColours.OwnHighlight);
        }
    }

    private static void SetNameColour(GameObject playerContainer, Color colour) {
        var name = playerContainer.FindGameObjectInChildren(UsernameObjectName);
        if (name != null && name.TryGetComponent<TextMeshPro>(out var text)) {
            text.color = colour;
        }
    }

    /// <summary>
    /// Remove the name from the local player.
    /// </summary>
    private void RemoveNameFromLocalPlayer() {
        if (HeroController.instance) {
            RemoveNameFromPlayer(HeroController.instance.gameObject);
        }
    }

    /// <summary>
    /// Remove the name of a given player container.
    /// </summary>
    /// <param name="playerContainer">The GameObject for the player container.</param>
    private void RemoveNameFromPlayer(GameObject playerContainer) {
        // Get the name object
        var nameObject = playerContainer.FindGameObjectInChildren(UsernameObjectName);

        // Deactivate it if it exists
        if (nameObject) {
            nameObject.SetActive(false);
        }
    }

    /// <summary>
    /// Callback method for when the server settings are updated.
    /// </summary>
    /// <param name="displayNamesChanged">Whether the display names setting changed.</param>
    public void OnServerSettingsUpdated(bool displayNamesChanged) {
        if (displayNamesChanged) {
            foreach (var playerData in _playerData.Values) {
                if (playerData.PlayerContainer == null) {
                    continue;
                }

                var nameObject = playerData.PlayerContainer.FindGameObjectInChildren(UsernameObjectName);
                if (nameObject) {
                    nameObject.SetActive(_serverSettings.DisplayNames);
                }
            }

            var localPlayerObject = HeroController.instance.gameObject;
            if (localPlayerObject) {
                var nameObject = localPlayerObject.FindGameObjectInChildren(UsernameObjectName);
                if (nameObject) {
                    nameObject.SetActive(_serverSettings.DisplayNames);
                }
            }
        }
    }

    /// <summary>
    /// Create a new username object and add it as a child of a player container.
    /// </summary>
    /// <param name="playerContainer">The player container to add the username object as a child of.</param>
    /// <returns>The new GameObject that was created for the username.</returns>
    internal static GameObject CreateUsername(GameObject playerContainer) {
        var nameObject = new GameObject(UsernameObjectName) {
            transform = {
                position = playerContainer.transform.position + Vector3.up * 1.5f
            }
        };
        nameObject.transform.SetParent(playerContainer.transform);
        nameObject.transform.localScale = new Vector3(0.25f, 0.25f, nameObject.transform.localScale.z);

        nameObject.AddComponent<KeepWorldScalePositive>();
        nameObject.AddComponent<NameWhileHidden>();

        // Add a TextMeshPro component to it, so we can render text
        var textMeshObject = nameObject.AddComponent<TextMeshPro>();
        textMeshObject.text = UsernameObjectName;
        textMeshObject.alignment = TextAlignmentOptions.Center;
        textMeshObject.font = Ui.Resources.FontManager.InGameNameFont;
        textMeshObject.fontSize = 22;

        nameObject.transform.SetParent(playerContainer.transform);

        return nameObject;
    }
}
