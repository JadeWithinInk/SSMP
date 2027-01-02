using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Sockets;
using GlobalEnums;
using MonoMod.RuntimeDetour;
using SSMP.Game.Client;
using SSMP.Game.Client.Save;
using SSMP.Game.Settings;
using SSMP.Hooks;
using SSMP.Logging;
using SSMP.Networking.Client;
using SSMP.Networking.Transport.Common;
using SSMP.Ui.Component;
using SSMP.Ui.Chat;
using SSMP.Ui.Util;
using SSMP.Util;
using Steamworks;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Logger = SSMP.Logging.Logger;
using Object = UnityEngine.Object;
using SteamManager = SSMP.Game.SteamManager;

namespace SSMP.Ui;

internal partial class UiManager {
    #region Constants

    /// <summary>
    /// The font size for normal text elements (24 pixels).
    /// Used for general UI labels and buttons.
    /// </summary>
    public const int NormalFontSize = 24;

    /// <summary>
    /// The font size for subtitle and secondary text (22 pixels).
    /// </summary>
    public const int SubTextFontSize = 22;
    
    /// <summary>
    /// The localhost IP address used for self-connecting.
    /// When hosting, the host automatically connects to their own server using this address.
    /// </summary>
    private const string LocalhostAddress = "127.0.0.1";
    
    /// <summary>
    /// Button name for the multiplayer menu button in the main menu.
    /// </summary>
    private const string MultiplayerButtonName = "StartMultiplayerButton";
    
    /// <summary>
    /// Localization key for the multiplayer button text.
    /// </summary>
    private const string MultiplayerButtonKey = "StartMultiplayerBtn";
    private const string RosaryGiftsButtonKey = "SSMPRosaryGifts";
    private const string PersonalSettingsButtonKey = "SSMPPersonalSettings";
    private const string RoomSettingsButtonKey = "SSMPRoomSettings";
    private const string ReturnRoomButtonKey = "SSMPReturnRoom";
    private const string ReportButtonKey = "SSMPEncounterReport";
    private const string HandbookButtonKey = "SSMPHandbook";
    private const string QuickSaveButtonKey = "SSMPQuickSave";
    
    /// <summary>
    /// Localization sheet name for main menu text.
    /// </summary>
    private const string MainMenuSheet = "MainMenu";
    
    /// <summary>
    /// Name of the back button in save profile menu.
    /// </summary>
    private const string BackButtonName = "BackButton";

    /// <summary>
    /// Ratio for scaling UI elements based on screen height.
    /// Calculated as (actual screen height) / 1080, where 1080 is the reference resolution.
    /// </summary>
    public static readonly float ScreenHeightRatio = Screen.height / 1080f;

    #endregion

    #region Singleton Accessors

    /// <summary>
    /// Shorthand accessor for the GameManager singleton instance.
    /// </summary>
    // ReSharper disable once InconsistentNaming
    private static GameManager GM => GameManager.instance;

    /// <summary>
    /// Shorthand accessor for the UIManager singleton instance.
    /// The game's built-in UI manager for menu navigation.
    /// </summary>
    // ReSharper disable once InconsistentNaming
    private static UIManager UM => UIManager.instance;

    /// <summary>
    /// Shorthand accessor for the InputHandler singleton instance.
    /// Handles keyboard/controller input for the game.
    /// </summary>
    // ReSharper disable once InconsistentNaming
    private static InputHandler IH => InputHandler.Instance;

    #endregion

    #region Static Fields

    /// <summary>
    /// Root GameObject containing all multiplayer UI elements.
    /// Persists across scene changes (DontDestroyOnLoad).
    /// </summary>
    internal static GameObject? UiGameObject;

    private static SystemNotices? _notices;
    private static LocalCommandInput? _commands;
    private ChatBox? _chat;
    internal void ShowChat(string sender, string text) => _chat?.Show(sender, text);
    internal static bool EnteringCommand => _commands?.IsOpen == true;
    internal static void Notify(string message) => _notices?.Show(message);
    internal event Action<string>? CommandEntered;
    internal event Action<string>? ChatEntered;

    #endregion

    #region Events

    /// <summary>
    /// Event raised when the user requests to start hosting a server from the UI.
    /// Parameters: address, port, username, transport type, fallback address.
    /// </summary>
    public event Action<string, int, string, TransportType, string?>? RequestServerStartHostEvent;

    /// <summary>
    /// Event raised when the user requests to stop hosting the current server.
    /// </summary>
    public event Action? RequestServerStopHostEvent;

    /// <summary>
    /// Event raised when the user requests to connect to a server from the UI.
    /// Parameters: address, port, username, transport type, is auto-connect (localhost), fallback address.
    /// </summary>
    public event Action<string, int, string, TransportType, bool, string?, Socket?>? RequestClientConnectEvent;

    /// <summary>
    /// Event raised when the user requests to disconnect from the current server.
    /// </summary>
    public event Action? RequestClientDisconnectEvent;

    /// <summary>
    /// Event raised when a save loads after hosting already started for it, which a two-player save does while it
    /// waits in the menu for its partner.
    /// </summary>
    public event Action? HostSaveLoadedEvent;

    /// <summary>
    /// Event raised when hosting that started before a save loaded stops without the save loading, because the
    /// connection failed or was lost.
    /// </summary>
    public event Action? HostBeforeSaveStoppedEvent;

    /// <summary>
    /// Event raised when the save menu of hosting closes without a save, like when Back is pressed.
    /// </summary>
    public event Action? HostSaveSelectionClosedEvent;

    /// <summary>
    /// Event raised when the local player says they are ready in the waiting room, or takes it back, so that the
    /// other player is told.
    /// </summary>
    public event Action<bool>? ReadyToggledEvent;

    /// <summary>
    /// Event raised when everyone in the waiting room is ready, so a player who joined chooses the save their game
    /// held back.
    /// </summary>
    public event Action? BothReadyEvent;

    #endregion

    #region Fields

    /// <summary>
    /// Mod settings instance containing user preferences.
    /// Used to load saved connection details and display settings.
    /// </summary>
    private readonly ModSettings _modSettings;

    /// <summary>
    /// Network client instance for checking connection state.
    /// Used to determine if UI should show connected/disconnected state.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// The connection interface UI component.
    /// Provides host/join controls and connection status display.
    /// </summary>
    private ConnectInterface _connectInterface = null!;

    /// <summary>
    /// Unity EventSystem for handling UI input and navigation.
    /// Required for button clicks and keyboard navigation.
    /// </summary>
    private EventSystem _eventSystem = null!;
    
    /// <summary>
    /// Component group controlling visibility of connection UI elements.
    /// Shown in main menu, hidden during gameplay.
    /// </summary>
    private ComponentGroup _connectGroup = null!;

    /// <summary>
    /// Component group for in-game UI elements (notifications, ping).
    /// Shown during gameplay, hidden in menus and non-gameplay scenes.
    /// </summary>
    private ComponentGroup? _inGameGroup;
    
    /// <summary>
    /// The ping display interface showing network latency.
    /// Only visible when connected to a server.
    /// </summary>
    private PingInterface _pingInterface = null!;
    private Text? _roomPauseLabel;

    /// <summary>
    /// Has the ping display of the player who hosts show what the client that loses the most of what it sends to their
    /// server loses (see PingInterface.HostedLoss).
    /// </summary>
    /// <param name="hostedLoss">That share, or null while no server of this game runs.</param>
    public void SetHostedLoss(Func<float?> hostedLoss) {
        _pingInterface.HostedLoss = hostedLoss;
    }

    /// <summary>
    /// The line in game that offers a two-player save with the other player.
    /// </summary>
    private CoopPromptInterface _coopPromptInterface = null!;

    /// <summary>
    /// The line in game, at the bottom of the screen, that says whose round of a game a player watches.
    /// </summary>
    private CoopPromptInterface _minigamePromptInterface = null!;

    /// <summary>
    /// The health bars of creatures that were hurt.
    /// </summary>
    private EnemyHealthBars? _enemyHealthBars;

    /// <summary>
    /// Original event triggers for the save selection screen's back button.
    /// Stored when overridden to return to multiplayer menu instead of main menu.
    /// Restored when exiting save selection.
    /// </summary>
    private List<EventTrigger.Entry> _originalBackTriggers = null!;

    /// <summary>
    /// Callback action executed when save slot selection finishes.
    /// Boolean parameter: true if save was selected, false if back button was pressed.
    /// </summary>
    private Action<bool>? _saveSlotSelectedAction;

    /// <summary>
    /// Whether the save slot selection menu is currently active/opening.
    /// Prevents re-entrancy and duplicate hook registration.
    /// </summary>
    private bool _isSlotSelectionActive;

    /// <summary>
    /// Whether the save selection opened from the multiplayer menu is on screen and waiting for a save to be chosen.
    /// Narrower than <see cref="_isSlotSelectionActive"/>, which stays set while a chosen save loads.
    /// </summary>
    private bool _saveMenuAwaitingChoice;

    /// <summary>
    /// The hook on the one method every menu button of the game answers a cancel with.
    /// </summary>
    private Hook? _menuCancelHook;

    /// <summary>
    /// The hook on the game's way back to the main menu, which lets one go at a time and leaves the game with the others
    /// as it starts.
    /// </summary>
    private Hook? _menuReturnHook;

    /// <summary>
    /// The game manager whose way back to the main menu is under way, if one is. The game manager goes with the game
    /// that it ran, so a way back that reaches the menu ends with it, and the next game starts with none.
    /// </summary>
    private static GameManager? _returningManager;

    /// <summary>
    /// Whether the game is being asked for its way back to the main menu by the mod's own, which is taken for a
    /// connection that is over: what takes it ends the connection itself, without a word to the server, which knows
    /// already, so the way back leaves nothing more.
    /// </summary>
    private bool _askedForAConnectionOver;

    /// <summary>
    /// Whether the save slot selection is open for hosting, which the host reaches from the waiting room with their
    /// game open already.
    /// </summary>
    public bool IsSelectingHostSave { get; private set; }

    private bool _openingMultiplayerMenu;
    private CSteamID? _requestedSteamLobby;

    #endregion

    #region Properties

    /// <summary>
    /// Public accessor for the connect interface.
    /// Used by server manager to access MmsClient for HolePunch lobby cleanup.
    /// </summary>
    public ConnectInterface ConnectInterface => _connectInterface;

    /// <summary>
    /// The line in game that offers a two-player save, which the two-player saves themselves put text into.
    /// </summary>
    public CoopPromptInterface CoopPrompt => _coopPromptInterface;

    private CoopSave? _coopSave;
    private GiftInterface? _giftInterface;
    private MenuButton? _giftSettingsButton;
    private MenuButton? _roomSettingsButton, _personalSettingsButton;
    private bool? _showOnlineOptions;
    private RoomSettingsLink? _roomSettingsLink;
    private PauseSettingsMenu? _pauseSettings;
    private QuickSaveInterface? _quickSave;
    private MenuButton? _quickEntry, _reportEntry, _handbookEntry;
    private HandbookMenu? _handbook;
    private Selectable? _pauseResume, _pauseOptions;
    private EncounterReportMenu? _battleReport;
    private LastRoom? _returnAfterSave;
    private bool _pauseEntryReturns;
    private BugReportMenu? _bugReportMenu;
    private (TransportType Transport, bool Host)? _lastConnectionAttempt;
    private string? _lastGameplayScene;
    private MenuButton _gameOptionsButton = null!;
    private MenuButton _audioOptionsButton = null!;
    public void BindCoopSave(CoopSave save) {
        _coopSave = save;
        save.CloseRematchMenu = () => _rematch?.Close();
    }

    internal void SetRoomSettings(RoomSettingsLink link) {
        link.SteelCheckpoint = () => {
            if (_coopSave == null || !_netClient.IsConnected) return "";
            return _coopSave.SteelCheckpoint()?.Label ?? "";
        };
        _roomSettingsLink = link;
        _connectInterface.SetRoomSettings(link);
    }

    internal TeammateSelection NeedleSelection { get; } = new();

    /// <summary>
    /// The line in game, at the bottom of the screen, that says whose round of a game a player watches, and how to
    /// watch another player's or stop.
    /// </summary>
    public CoopPromptInterface MinigamePrompt => _minigamePromptInterface;

    #endregion

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="UiManager"/> class.
    /// </summary>
    /// <param name="modSettings">Mod settings for loading user preferences</param>
    /// <param name="netClient">Network client for checking connection state</param>
    public UiManager(ModSettings modSettings, NetClient netClient) {
        _modSettings = modSettings;
        _netClient = netClient;
    }

    #endregion

    #region Initialization

    /// <summary>
    /// Initializes the UI manager by creating all UI components and registering event hooks.
    /// Should be called once during mod startup.
    /// </summary>
    /// <remarks>
    /// Initialization process:
    /// 1. Registers hooks for UI state changes (paused, scene changes)
    /// 2. Registers language hooks for multiplayer button text
    /// 3. Sets up event hooks for menu navigation
    /// 4. Creates all UI components (connection menu, notifications, ping)
    /// 5. Registers input checking for hotkeys
    /// </remarks>
    public void Initialize() {
        RegisterEventHooks();
        SetupUi();
        
        MonoBehaviourUtil.Instance.OnUpdateEvent += CheckKeyBinds;
    }

    /// <summary>
    /// Registers all event hooks for UI state management and menu integration.
    /// </summary>
    private void RegisterEventHooks() {
        RegisterUiStateHooks();
        RegisterLanguageHooks();
        RegisterMenuHooks();
    }

    /// <summary>
    /// Registers hooks for UI state changes (pause, scene changes).
    /// </summary>
    private void RegisterUiStateHooks() {
        EventHooks.UIManagerSetState += OnUiStateChanged;
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += OnSceneChanged;
    }

    /// <summary>
    /// Registers language system hooks for multiplayer button text.
    /// </summary>
    private void RegisterLanguageHooks() {
        EventHooks.LanguageHas += OnLanguageHas;
        EventHooks.LanguageGet += OnLanguageGet;
    }

    /// <summary>
    /// Registers menu navigation hooks.
    /// </summary>
    private void RegisterMenuHooks() {
        EventHooks.UIManagerUIGoToMainMenu += TryAddMultiplayerScreen;
        SteamManager.LobbyJoinRequestedEvent += OnSteamLobbyJoinRequested;
        _menuCancelHook = HookMenuCancel();
        _menuReturnHook = HookMenuReturn();
    }

    /// <summary>
    /// Lets the game go back to the main menu one way at a time (USER 10-22 "啥都点不了"). Two at once, as when the
    /// mod went back for a lost connection while the quit of the pause menu was pressed too, each load the scene of
    /// the main menu, the second over the first. The menu manager of the first then stays, with the title that it
    /// knows gone with the first scene, and the one of the second is thrown away as a spare. The game's own step into
    /// the main menu threw on that title after it had taken the menu's input away, and nothing could be pressed.
    /// </summary>
    private Hook? HookMenuReturn() {
        try {
            var method = typeof(GameManager).GetMethod(
                nameof(GameManager.ReturnToMainMenu),
                [typeof(bool), typeof(Action<bool>), typeof(bool), typeof(bool)]
            );
            if (method == null) {
                Logger.Warn("Could not find how the game goes back to the main menu, so it may go there twice at once");
                return null;
            }

            return new Hook(
                method,
                (Func<Func<GameManager, bool, Action<bool>, bool, bool, IEnumerator>, GameManager, bool, Action<bool>,
                    bool, bool, IEnumerator>) OnMenuReturn
            );
        } catch (Exception e) {
            Logger.Error($"Could not hook how the game goes back to the main menu:\n{e}");
            return null;
        }
    }

    /// <summary>
    /// Starts the game's way back to the main menu, unless one is under way already, and leaves the game with the
    /// others as it starts (see <see cref="LeaveTheGame"/>), unless the mod's own way back for a connection that is
    /// over asks for it (see <see cref="_askedForAConnectionOver"/>).
    /// </summary>
    private IEnumerator OnMenuReturn(
        Func<GameManager, bool, Action<bool>, bool, bool, IEnumerator> orig,
        GameManager self,
        bool willSave,
        Action<bool> callback,
        bool isEndGame,
        bool forceMainMenu
    ) {
        if (_returningManager != null && _returningManager == self) {
            Logger.Info("The game is on its way back to the main menu already, so a second way there is not started");
            return NoMenuReturn();
        }

        _returningManager = self;
        if (RematchProtected || _returningFromRematch) willSave = false;
        _rematch?.Close();
        if (!_askedForAConnectionOver) {
            _coopSave?.LeaveRematchForMenu();
            LeaveTheGame();
        }

        return ReturnOnce(orig(self, willSave, callback, isEndGame, forceMainMenu), self);
    }

    /// <summary>
    /// Runs the game's way back to the main menu, which ends as one when it stops short of the menu: when the save
    /// before it fails, the game stays where it is, and when a step of it throws, nothing more of it runs.
    /// </summary>
    private static IEnumerator ReturnOnce(IEnumerator menuReturn, GameManager manager) {
        try {
            while (menuReturn.MoveNext()) {
                yield return menuReturn.Current;
            }
        } finally {
            if (_returningManager == manager) {
                _returningManager = null;
            }
        }
    }

    /// <summary>
    /// The way back to the main menu that the second one is: none.
    /// </summary>
    private static IEnumerator NoMenuReturn() {
        yield break;
    }

    /// <summary>
    /// Takes a cancel on the save selection opened from the multiplayer menu back to the multiplayer menu, the way
    /// the back button of that screen already does.
    ///
    /// A cancel from a gamepad or a keyboard goes to whatever is selected, which on that screen is a save slot, and a
    /// slot answers it the way the game's own save selection does: by going to the main menu. That leaves this menu
    /// believing a save is still being chosen, so the next request to choose one was quietly ignored. It never came
    /// up only because every cancel on that screen used to be thrown away along with every confirm.
    /// </summary>
    private Hook? HookMenuCancel() {
        try {
            var method = typeof(MenuSelectable).GetMethod(nameof(MenuSelectable.OnCancel), [typeof(BaseEventData)]);
            if (method == null) {
                Logger.Warn("Could not find how a menu button answers a cancel, so one leaves the save selection " +
                            "for the main menu");
                return null;
            }

            return new Hook(
                method,
                (Action<Action<MenuSelectable, BaseEventData>, MenuSelectable, BaseEventData>) OnMenuCancel
            );
        } catch (Exception e) {
            Logger.Error($"Could not hook how a menu button answers a cancel:\n{e}");
            return null;
        }
    }

    /// <summary>
    /// Answers a cancel on a save slot or the back button of the save selection opened from the multiplayer menu
    /// with that screen's own way back, and leaves every other cancel to the game - including the ones inside a
    /// slot, such as the prompt that asks whether to clear it.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The menu button that was cancelled on.</param>
    /// <param name="eventData">The event.</param>
    private void OnMenuCancel(Action<MenuSelectable, BaseEventData> orig, MenuSelectable self, BaseEventData eventData) {
        if (_updateMenu is { IsOpen: true }) return;
        if (_battleReport is { IsOpen: true } || _handbook is { IsOpen: true } || _rematch is { IsOpen: true }) return;
        if (UM.uiState == UIState.PAUSED &&
            (self == _quickEntry || self == _reportEntry || self == _handbookEntry || self == _rematchEntry)) {
            UM.TogglePauseGame();
            return;
        }
        if (_saveMenuAwaitingChoice && _isSlotSelectionActive && self.interactable &&
            (self is SaveSlotButton || self.gameObject == FindSaveMenuBackButton())) {
            OnSaveMenuBackPressed();
            return;
        }

        orig(self, eventData);
    }

    #endregion

    #region Event Handlers

    /// <summary>
    /// Handles UI state changes to show/hide in-game UI elements.
    /// </summary>
    private void OnUiStateChanged(object _, UIState state) {
        var shouldShow = state != UIState.PAUSED && !SceneUtil.IsNonGameplayScene(SceneUtil.GetCurrentSceneName());
        _inGameGroup?.SetActive(shouldShow);
    }

    /// <summary>
    /// Handles scene changes to manage UI visibility and event system state.
    /// </summary>
    private void OnSceneChanged(UnityEngine.SceneManagement.Scene oldScene, UnityEngine.SceneManagement.Scene newScene) {
        if (EncounterDps.LastRound?.SummaryTimer is { Started: true } timer) timer.Close();
        _commands?.Close();
        _handbook?.Close();
        _battleReport?.Close();
        _rematch?.Close();
        _quickSave?.Reset();
        _updateMenu?.Close();
        _bugReportMenu?.Close();
        _giftInterface?.Reset();
        _pauseSettings?.Close();
        var isNonGameplayScene = SceneUtil.IsNonGameplayScene(newScene.name);
        if (newScene.name == "Menu_Title") HideMultiplayerMenu();
        else if (oldScene.name == "Menu_Title") _requestedSteamLobby = null;
        if (!string.IsNullOrEmpty(oldScene.name) && !SceneUtil.IsNonGameplayScene(oldScene.name)) {
            _lastGameplayScene = oldScene.name;
        }

        if (_eventSystem != null) {
            _eventSystem.enabled = !isNonGameplayScene;
        }

        _inGameGroup?.SetActive(!isNonGameplayScene);
    }

    /// <summary>
    /// Handles language system queries for custom text keys.
    /// </summary>
    private bool? OnLanguageHas(string key, string sheet) =>
        sheet == MainMenuSheet && key is MultiplayerButtonKey or RosaryGiftsButtonKey or RoomSettingsButtonKey or PersonalSettingsButtonKey or
            QuickSaveButtonKey or ReportButtonKey or HandbookButtonKey or RematchButtonKey or ReturnRoomButtonKey ? true : null;

    /// <summary>
    /// Provides localized text for custom UI elements.
    /// </summary>
    private string? OnLanguageGet(string key, string sheet) => sheet != MainMenuSheet ? null : key switch {
        MultiplayerButtonKey => Lang.Pick("Start Multiplayer", "开始联机"),
        RosaryGiftsButtonKey => Lang.Pick("Gift rosaries", "赠送念珠"),
        PersonalSettingsButtonKey => Lang.Pick("Personal settings", "个人设置"),
        RoomSettingsButtonKey => Lang.Pick("Room settings", "房间设置"),
        ReturnRoomButtonKey => Lang.Pick("Save and rejoin room", "保存并回到房间"),
        ReportButtonKey => Lang.Pick("Last battle", "最近战报"),
        HandbookButtonKey => HandbookMenu.Title,
        RematchButtonKey => RematchMenu.Title,
        QuickSaveButtonKey => Lang.Pick("Co-op save", "联机存档"),
        _ => null
    };

    /// <summary>
    /// Leaves the game with the others, and stops hosting it, as the game goes back to the main menu: by every way
    /// there, not by the quit of the pause menu alone. After an ending the game goes back to the main menu by itself,
    /// and both players sat at the main menu still in one game until the host's game was closed (USER 11-07 "通关一个
    /// 结局之后会回到主菜单，但是没有断开连接，过了好一会儿才断开"); and a quit of the pause menu that the game turns
    /// down, while it lets no one save and quit, left the game with the others while the player stayed in theirs.
    /// </summary>
    internal void LeaveTheGame() {
        RequestClientDisconnectEvent?.Invoke();
        RequestServerStopHostEvent?.Invoke();

        // Choosing a save deliberately leaves the slot selection marked active, so that the menu cannot be reopened
        // while the game loads it. Nothing cleared it afterwards, so hosting again after coming back here did nothing
        // whatsoever: the save menu found the selection still active and never opened. No message either, because
        // there was no failure - only a press that quietly led nowhere.
        _isSlotSelectionActive = false;
        IsSelectingHostSave = false;
        _hostStartedBeforeSave = false;
    }

    #endregion

    #region UI Setup

    /// <summary>
    /// Sets up all UI components including canvas, event system, and multiplayer interfaces.
    /// Creates the UI hierarchy and initializes all interface components.
    /// </summary>
    private void SetupUi() {
        Resources.FontManager.LoadFonts();
        
        CreateRootCanvas();
        CreateEventSystem();
        PadNavigation.KeepKeysFromPressing();
        CreateUiComponents();
        RegisterInterfaceCallbacks();

        _enemyHealthBars = new EnemyHealthBars(_modSettings);
        _enemyHealthBars.Start();
        
        TryAddMultiplayerScreen();
    }

    /// <summary>
    /// Creates the root canvas for all multiplayer UI.
    /// </summary>
    private void CreateRootCanvas() {
        UiGameObject = new GameObject("SSMP_UI");

        var canvas = UiGameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        var canvasScaler = UiGameObject.AddComponent<CanvasScaler>();
        canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        canvasScaler.referenceResolution = new Vector2(1920f, 1080f);
        canvasScaler.matchWidthOrHeight = 1f;
        canvasScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        
        UiGameObject.AddComponent<GraphicRaycaster>();

        // The frame around what a gamepad has selected in the mod's menus
        PadFocusFrame.Create(UiGameObject);
        Object.DontDestroyOnLoad(UiGameObject);
    }

    /// <summary>
    /// Creates the Unity EventSystem for handling UI input.
    /// </summary>
    private void CreateEventSystem() {
        var eventSystemObj = new GameObject("SSMP_EventSystem");

        _eventSystem = eventSystemObj.AddComponent<EventSystem>();
        _eventSystem.sendNavigationEvents = true;
        _eventSystem.pixelDragThreshold = 10;

        // The rule that keeps this one out of the way in menus lives in the scene change handler, and a scene change
        // is exactly what does not happen next: this is built while the main menu is already loaded, so nothing
        // applied the rule until the game was entered. That left a second event system running through the
        // multiplayer menu, the waiting room and the save selection - the screens where the game's own handling of a
        // gamepad has to work, and where a gamepad could move between saves but not open one.
        _eventSystem.enabled = !SceneUtil.IsNonGameplayScene(SceneUtil.GetCurrentSceneName());

        eventSystemObj.AddComponent<StandaloneInputModule>();
        Object.DontDestroyOnLoad(eventSystemObj);
    }

    /// <summary>
    /// Creates all UI component groups and interfaces.
    /// </summary>
    private void CreateUiComponents() {
        var uiGroup = new ComponentGroup();

        CreateConnectionInterface(uiGroup);
        CreateInGameInterface(uiGroup);
    }

    /// <summary>
    /// Creates the connection interface for the multiplayer menu.
    /// </summary>
    private void CreateConnectionInterface(ComponentGroup parent) {
        _connectGroup = new ComponentGroup(false, parent);
        _connectInterface = new ConnectInterface(_modSettings, _connectGroup, OpenBugReport, HandlePauseKey,
            () => _netClient.ConnectionStatus == ClientConnectionStatus.NotConnected && _coopSave?.SteelPending != true);
    }

    /// <summary>
    /// Creates the in-game interface (notifications and ping display).
    /// </summary>
    private void CreateInGameInterface(ComponentGroup parent) {
        _inGameGroup = new ComponentGroup(parent: parent);

        _notices = new SystemNotices(UiGameObject!.transform);
        _chat = new ChatBox(UiGameObject.transform);
        ChatHeldKeys.Register(() => _netClient.IsConnected);
        _commands = new LocalCommandInput(_modSettings, command => CommandEntered?.Invoke(command),
            text => ChatEntered?.Invoke(text));

        var pingGroup = new ComponentGroup(parent: _inGameGroup);
        _pingInterface = new PingInterface(pingGroup, _modSettings, _netClient);

        var topRightHud = new TopRightHud(UiGameObject!, _modSettings, this);
        MonoBehaviourUtil.Instance.OnLateUpdateEvent += topRightHud.Tick;

        var coopPromptGroup = new ComponentGroup(parent: _inGameGroup);
        _coopPromptInterface = new CoopPromptInterface(coopPromptGroup);

        var minigamePromptGroup = new ComponentGroup(parent: _inGameGroup);
        _minigamePromptInterface = new CoopPromptInterface(
            minigamePromptGroup, CoopPromptInterface.BottomLineTopMargin
        );
        if (_coopSave != null) {
            _giftInterface = new GiftInterface(this, _coopSave, _netClient, _modSettings);
            _quickSave = new QuickSaveInterface(UiGameObject!, _coopSave, _modSettings);
        }
    }

    /// <summary>
    /// Registers callbacks for interface button events.
    /// </summary>
    private void RegisterInterfaceCallbacks() {
        _connectInterface.UpdatesRequested += check => OpenUpdates(check);
        _connectInterface.HandbookRequested += () => OpenHandbook(false);
        _connectInterface.VersionRejected += conflict => OpenUpdates(false, conflict);
        _connectInterface.ConnectButtonPressed += OnConnectRequested;
        _connectInterface.StartHostWithoutSavePressed += StartHostWithoutSave;
        _connectInterface.HostSaveSelectionRequested += OpenHostSaveSelection;
        _connectInterface.StopWaitingRoomHostingEvent += StopHostBeforeSave;
        _connectInterface.LeaveJoinedRoomEvent += () => RequestClientDisconnectEvent?.Invoke();
        _connectInterface.JoinSaveSelectionRequested += () => BothReadyEvent?.Invoke();
        _connectInterface.WaitingRoomReadyToggled += ready => ReadyToggledEvent?.Invoke(ready);

        // Both are multicast and already have listeners elsewhere, so the waiting room just adds itself
        HostSaveSelectionClosedEvent += _connectInterface.OnHostSaveSelectionClosed;
        HostSaveLoadedEvent += _connectInterface.OnHostSaveLoaded;
    }

    /// <summary>
    /// Whether hosting started before the chosen save loaded. Every host opens their game in the waiting room before
    /// choosing a save, and a two-player save waits in the menu for its partner on it.
    /// </summary>
    private bool _hostStartedBeforeSave;

    /// <summary>
    /// Whether hosting runs while the save menu is open for hosting, so a two-player save can wait there for its
    /// partner.
    /// </summary>
    public bool IsHostingBeforeSave => _hostStartedBeforeSave;

    /// <summary>
    /// Stops hosting that started before the save loaded, for when the player stops waiting for their partner.
    /// </summary>
    public void StopHostBeforeSave() {
        if (!_hostStartedBeforeSave) {
            return;
        }

        _hostStartedBeforeSave = false;
        RequestClientDisconnectEvent?.Invoke();
        RequestServerStopHostEvent?.Invoke();
    }

    /// <summary>
    /// Starts hosting without opening the save selection, so the host can wait on a screen of their own until their
    /// teammate is in. The save is chosen afterwards through <see cref="OpenHostSaveSelection"/>.
    /// </summary>
    public void StartHostWithoutSave(
        string address,
        int port,
        string username,
        TransportType transportType,
        string? fallbackAddress
    ) {
        if (_hostStartedBeforeSave) {
            return;
        }
        _lastConnectionAttempt = (transportType, true);

        // The same state the save menu uses when a two-player save hosts before loading, so that choosing the save
        // later does not try to start a second server
        _hostStartedBeforeSave = true;

        try {
            RequestServerStartHostEvent?.Invoke(address, port, username, transportType, fallbackAddress);
        } catch (Exception e) {
            // Like a port of direct IP that another program has. Left as it was, the state above kept every later
            // press from hosting, and the waiting room waited on a server that never ran.
            Logger.Error($"Could not start hosting on port {port}:\n{e}");
            _hostStartedBeforeSave = false;
            RequestServerStopHostEvent?.Invoke();
            _connectInterface.OnHostStartFailed(port, e);
            return;
        }

        RequestClientConnectEvent?.Invoke(LocalhostAddress, port, username, transportType, true, null, null);
    }

    /// <summary>
    /// Opens the save selection for a host that is already hosting, for when they are done waiting for their teammate.
    /// </summary>
    public void OpenHostSaveSelection() {
        if (_isSlotSelectionActive) {
            return;
        }

        IsSelectingHostSave = true;

        OpenSaveSlotSelection(saveSelected => {
            IsSelectingHostSave = false;

            if (!saveSelected) {
                // Deliberately not stopping the hosting that the waiting room started: the game stays open and the
                // teammate stays connected, and this event puts the host back on the waiting room so a mis-press does
                // not cost them the lobby.
                HostSaveSelectionClosedEvent?.Invoke();
                return;
            }

            _hostStartedBeforeSave = false;
            HostSaveLoadedEvent?.Invoke();
        });
    }

    /// <summary>
    /// Tells the connection UI that a player joined, so a host waiting for them sees it.
    /// </summary>
    /// <param name="player">The player that joined.</param>
    public void OnPlayerJoined(ClientPlayerData player) => _connectInterface.OnPlayerJoined(player);

    /// <summary>
    /// Tells the connection UI that a player left.
    /// </summary>
    /// <param name="id">The connection that left.</param>
    public void OnPlayerLeft(ushort id) => _connectInterface.OnPlayerLeft(id);

    /// <summary>
    /// Shows the waiting room to a player who joined someone else's game, rather than opening their save selection
    /// straight away.
    /// </summary>
    /// <param name="others">The players already on the server.</param>
    public void ShowJoinWaitingRoom(IEnumerable<ClientPlayerData> others) => _connectInterface.ShowJoinWaitingRoom(others);

    /// <summary>
    /// Tells the waiting room that the other player said they are ready, or took it back.
    /// </summary>
    /// <param name="id">The connection whose readiness changed.</param>
    /// <param name="ready">Whether they are ready now.</param>
    public void OnPartnerReadyChanged(ushort id, bool ready) => _connectInterface.OnPartnerReadyChanged(id, ready);

    /// <summary>
    /// Handles connect button press.
    /// </summary>
    private void OnConnectRequested(
        string address,
        int port,
        string username,
        TransportType transportType,
        string? fallbackAddress,
        Socket? socket
    ) {
        _lastConnectionAttempt = (transportType, false);
        RequestClientConnectEvent?.Invoke(address, port, username, transportType, false, fallbackAddress, socket);
    }

    #endregion

    #region Public Methods

    /// <summary>
    /// Enters the game from the multiplayer menu with current PlayerData.
    /// Assumes PlayerData is already populated with save file data.
    /// </summary>
    /// <param name="newGame">True to start a new game, false to continue existing save</param>
    public void EnterGameFromMultiplayerMenu(bool newGame) {
        _handbook?.Close();
        _updateMenu?.Close();
        _bugReportMenu?.Close();
        IH.StopUIInput();
        _connectGroup.SetActive(false);
        PlayMenuTransitionAudio();

        Logger.Debug($"Entering game from MP menu for {(newGame ? "new" : "continued")} game");
        
        if (newGame) {
            GM.StartCoroutine(GM.RunStartNewGame());
        } else {
            GM.ContinueGame();
        }
    }

    /// <summary>
    /// Plays audio for menu transition to game.
    /// </summary>
    private void PlayMenuTransitionAudio() {
        UM.uiAudioPlayer.PlayStartGame();
        MenuStyles.Instance?.StopAudio();
    }

    /// <summary>
    /// Returns to the main menu from in-game.
    /// Used when player disconnects from the current server.
    /// </summary>
    /// <param name="save">Whether to save the game before returning to menu</param>
    public void ReturnToMainMenuFromGame(bool save = true) {
        if (_coopSave?.SteelPending == true || _returningManager != null) return;
        if (_pendingMenuReturn != null && _pendingMenuReturn == GM) {
            if (!save) _skipReturnSave = true;
            return;
        }
        GM.StartCoroutine(PrepareMenuReturn(GM, save));
    }

    private static void CloseMapBeforeMenuReturn(GameManager game) {
        var hero = game.hero_ctrl;
        if (game.IsInSceneTransition || game.RespawningHero || game.playerData == null || hero == null ||
            hero.cState is not { dead: false, hazardDeath: false, hazardRespawning: false, transitioning: false }) return;

        if (game.playerData.isInventoryOpen) {
            var inventory = game.inventoryFSM;
            if (inventory == null || !inventory.isActiveAndEnabled || !inventory.Active) return;
            var panes = inventory.FsmVariables;
            var mapPane = panes.FindFsmGameObject("Map Pane")?.Value;
            if (mapPane != null && mapPane == panes.FindFsmGameObject("Current Pane")?.Value) {
                inventory.SendEvent("INVENTORY CANCEL");
            }
            return;
        }

        if (game.playerData.atBench) return;
        var map = hero.gameObject.LocateMyFSM("Map Control");
        if (map == null || !map.isActiveAndEnabled || !map.Active ||
            map.FsmVariables.FindFsmBool("Quick Map Open") is not { Value: true } ||
            map.Fsm.GetState("Fall Cancel") == null) return;
        if (map.FsmVariables.FindFsmBool("Queued Quick Map") is { } queued) queued.Value = false;
        map.SetState("Fall Cancel");
    }

    /// <summary>
    /// Returns to the main menu once a scene that is still loading has loaded, because the game doesn't wait for it and
    /// would load both at once, like when the connection is lost while the hero goes through a door.
    ///
    /// The game itself goes back to the menu only from its pause menu, with the world standing still, its menus no
    /// longer taking input, and no room load under way or about to start. This way back comes at any moment, so it
    /// stops the world and the menus the same way first. While the world went on, a hero falling as the other player
    /// left went through the exit at the foot of the room while the screen faded (USER 10-26 "一直显示加载"): the next
    /// room began to load behind the menu's own scene, and the menu's way there took away the game manager that was to
    /// show it. Unity starts nothing after a scene load that waits to be shown, not even the clean-up the menu's way
    /// waits for, so the menu never came.
    ///
    /// A room that the game loads ahead, as for a death or a ride, waits to be shown the same way, so those are ended
    /// first, as the game ends them before it changes rooms. The game never saves on its way to the menu while one is
    /// loaded ahead - its own quit is hidden then, and its emergency way back goes without saving - and nor does this.
    /// </summary>
    /// <param name="save">Whether to save the game before returning to menu</param>
    private IEnumerator ReturnToMainMenuAfterSceneLoad(bool save) {
        const float maxWaitTime = 10f;
        var waitEnd = Time.unscaledTime + maxWaitTime;
        while (GM.IsInSceneTransition && Time.unscaledTime < waitEnd) {
            yield return null;
        }

        if (_coopSave?.SteelPending == true) yield break;
        try {
            CloseMapBeforeMenuReturn(GM);
        } catch (Exception e) {
            Logger.Warn($"Could not close the map before returning to the main menu: {e}");
        }
        Logger.Info("Going back to the main menu with the world and the menus stopped, as from the game's pause menu");
        var timeScale = TimeManager.TimeScale;
        GM.SetTimeScale(0f);
        GM.inputHandler.StopUIInput();

        if (ScenePreloader.HasPendingOperations) {
            Logger.Info("Ending the rooms loaded ahead, and going back without saving, as the game does then");
            save = false;
            yield return EndRoomsLoadedAhead();
        }

        bool? saved = null;
        _askedForAConnectionOver = true;
        save &= !_skipReturnSave && !RematchProtected;
        var menuReturn = GM.ReturnToMainMenu(save, ok => saved = ok);
        _askedForAConnectionOver = false;
        yield return menuReturn;

        // The game stays where it is when its save fails, as it was
        if (save && saved == false) {
            Logger.Info("The save failed, so the game stays where it is");
            GM.inputHandler.StartUIInput();
            GM.SetTimeScale(timeScale);
        }
    }

    /// <summary>
    /// Ends the rooms that the game loaded ahead the way it does before it changes rooms: shows each, then unloads it.
    /// A failure is written down, and the way back to the main menu goes on, as the game's own room change does.
    /// </summary>
    private static IEnumerator EndRoomsLoadedAhead() {
        var ending = ScenePreloader.ForceEndPendingOperations();
        while (true) {
            try {
                if (!ending.MoveNext()) {
                    break;
                }
            } catch (Exception e) {
                Logger.Error($"Could not show a room that was loaded ahead:\n{e}");
                yield break;
            }

            yield return ending.Current;
        }

        try {
            ScenePreloader.Cleanup();
        } catch (Exception e) {
            Logger.Error($"Could not unload a room that was loaded ahead:\n{e}");
        }
    }

    /// <summary>
    /// Callback invoked when client successfully connects to a server.
    /// Updates UI to show connected state and enables ping display.
    /// </summary>
    public void OnSuccessfulConnect(string? directJoinStatus = null) {
        _connectInterface.OnSuccessfulConnect(directJoinStatus);
        _pingInterface.SetEnabled(true);
    }

    /// <summary>
    /// Callback invoked when client fails to connect to a server.
    /// Updates UI to show error message based on failure reason.
    /// </summary>
    /// <param name="result">The reason for connection failure</param>
    /// <param name="fallbackAddress">Optional fallback address (IP:Port) to attempt on failure.</param>
    public void OnFailedConnect(ConnectionFailedResult result, string? fallbackAddress = null) {
        _connectInterface.OnFailedConnect(result, fallbackAddress);
        EndHostBeforeSave();
    }

    /// <summary>
    /// Callback invoked when client disconnects from the server.
    /// Updates UI to show disconnected state and disables ping display.
    /// </summary>
    public void OnClientDisconnect() {
        _commands?.Close();
        _chat?.Clear();
        if (_saveMenuAwaitingChoice && UM != null) RestoreSaveMenuBackButton();
        _saveMenuAwaitingChoice = false;
        _saveSlotSelectedAction = null;
        UnregisterSaveSlotHooks();
        _connectInterface.OnClientDisconnect();
        _pingInterface.SetEnabled(false);
        _coopPromptInterface.Hide();
        _isSlotSelectionActive = false;
        EndHostBeforeSave();
    }

    internal void SetRoomPauseVisible(bool visible) {
        if (!visible) {
            if (_roomPauseLabel != null && _roomPauseLabel.gameObject.activeSelf) {
                _roomPauseLabel.gameObject.SetActive(false);
            }
            return;
        }

        if (_roomPauseLabel == null) {
            if (UiGameObject == null) return;

            var top = new Vector2(.5f, 1f);
            _roomPauseLabel = WaitingRoomPanel.CreateLabel(UiGameObject.transform, "Room Pause", "", top, top,
                new Vector2(480f, 42f), new Vector2(0f, -32f), 27, Color.white, TextAnchor.MiddleCenter);
            _roomPauseLabel.raycastTarget = false;
            var shadow = _roomPauseLabel.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color32(0, 0, 0, 200);
            shadow.effectDistance = new Vector2(1f, -1f);
        } else if (_roomPauseLabel.gameObject.activeSelf) {
            return;
        }

        var key = PauseManager.RoomPauseKey;
        _roomPauseLabel.font = Resources.FontManager.UIFontRegular;
        _roomPauseLabel.text = Lang.Pick($"Room paused · {key} to resume", $"联机已暂停 · 按 {key} 恢复");
        _roomPauseLabel.gameObject.SetActive(true);
    }

    /// <summary>
    /// Stops the server of hosting that started before a save loaded, after its connection failed or was lost, so that
    /// choosing the save again hosts again.
    /// </summary>
    private void EndHostBeforeSave() {
        if (!_hostStartedBeforeSave) {
            return;
        }

        _hostStartedBeforeSave = false;
        RequestServerStopHostEvent?.Invoke();
        HostBeforeSaveStoppedEvent?.Invoke();
    }

    #endregion

    #region Save Slot Selection

    /// <summary>
    /// Opens the save slot selection screen from the multiplayer menu.
    /// Used when hosting to select which save file to load.
    /// </summary>
    /// <param name="callback">
    /// Action executed when save selection finishes.
    /// Boolean parameter: true if save selected, false if back pressed.
    /// </param>
    /// <param name="join">The guest join allowed to choose a remembered slot.</param>
    public void OpenSaveSlotSelection(Action<bool>? callback = null, RoomJoin? join = null) {
        if (_isSlotSelectionActive) {
            Logger.Info("Save slot selection already active, ignoring request");
            return;
        }

        _isSlotSelectionActive = true;
        _saveSlotSelectedAction = CreateSaveSlotCallback(callback);
        
        // Ensure we don't have duplicate hooks
        UnregisterSaveSlotHooks();
        RegisterSaveSlotHooks();
        
        UM.StartCoroutine(GoToSaveMenu(_saveSlotSelectedAction, join));
    }

    /// <summary>
    /// Creates a wrapped callback that cleans up event hooks.
    /// </summary>
    private Action<bool> CreateSaveSlotCallback(Action<bool>? callback) {
        return saveSelected => {
            callback?.Invoke(saveSelected);
            UnregisterSaveSlotHooks();
            // Note: _isSlotSelectionActive is NOT reset here because if save is selected, 
            // the game loads and we don't want to allow reopening the menu.
            // It will be reset if Back is pressed.
            if (!saveSelected) {
                _isSlotSelectionActive = false;
            }
        };
    }

    /// <summary>
    /// Registers event hooks for save slot selection.
    /// </summary>
    private void RegisterSaveSlotHooks() {
        EventHooks.GameManagerStartNewGame += OnSaveSlotSelected;
        EventHooks.GameManagerContinueGame += OnSaveSlotSelected;
    }

    /// <summary>
    /// Removes save slot event hooks.
    /// </summary>
    private void UnregisterSaveSlotHooks() {
        EventHooks.GameManagerStartNewGame -= OnSaveSlotSelected;
        EventHooks.GameManagerContinueGame -= OnSaveSlotSelected;
    }

    /// <summary>
    /// Callback for when a save slot is selected (new game or continue).
    /// </summary>
    private void OnSaveSlotSelected() {
        _saveMenuAwaitingChoice = false;
        _saveSlotSelectedAction?.Invoke(true);
    }

    #endregion

    #region Multiplayer Button

    /// <summary>
    /// Attempts to add the "Start Multiplayer" button to the main menu.
    /// Does nothing if button already exists.
    /// </summary>
    private void TryAddMultiplayerScreen() {
        if (!ValidateMainMenuExists()) return;

        var existingButton = FindMultiplayerButton();
        if (existingButton != null) {
            ConfigureButtonTriggers(existingButton);
            FixMultiplayerButtonNavigation(existingButton);
            return;
        }

        CreateMultiplayerButton();
    }

    /// <summary>
    /// Validates that the main menu exists and is accessible.
    /// </summary>
    private bool ValidateMainMenuExists() {
        if (UM.mainMenuButtons?.gameObject != null) return true;
        
        Logger.Info("Main menu not available yet");
        return false;
    }

    /// <summary>
    /// Finds the existing multiplayer button if it exists.
    /// </summary>
    private GameObject? FindMultiplayerButton() {
        var button = UM.mainMenuButtons.gameObject.FindGameObjectInChildren(MultiplayerButtonName);
        if (button != null) {
            Logger.Info("Multiplayer button already exists");
        }
        return button;
    }

    /// <summary>
    /// Creates the multiplayer button by cloning the start game button.
    /// </summary>
    private void CreateMultiplayerButton() {
        var startGameBtn = UM.mainMenuButtons.startButton?.gameObject;
        if (startGameBtn == null) {
            Logger.Info("Start game button not found");
            return;
        }

        var multiplayerBtn = Object.Instantiate(startGameBtn, startGameBtn.transform.parent);
        ConfigureMultiplayerButton(multiplayerBtn);
        FixMultiplayerButtonNavigation(multiplayerBtn);
        
        UM.StartCoroutine(FixNavigationAfterInput(multiplayerBtn));
    }

    /// <summary>
    /// Configures the multiplayer button properties.
    /// </summary>
    private void ConfigureMultiplayerButton(GameObject button) {
        button.name = MultiplayerButtonName;
        button.transform.SetSiblingIndex(1);

        ConfigureButtonLocalization(button);
        ConfigureButtonTriggers(button);
    }

    /// <summary>
    /// Configures button text via localization system.
    /// </summary>
    private void ConfigureButtonLocalization(GameObject button, string key = MultiplayerButtonKey) {
        var autoLocalize = button.GetComponent<AutoLocalizeTextUI>();
        if (autoLocalize == null && key is QuickSaveButtonKey or ReturnRoomButtonKey or ReportButtonKey or
            HandbookButtonKey or RematchButtonKey) {
            autoLocalize = button.GetComponentInChildren<AutoLocalizeTextUI>(true);
            if (autoLocalize == null && button.GetComponentInChildren<Text>(true) is { } label) {
                label.text = OnLanguageGet(key, MainMenuSheet);
            }
        }
        if (autoLocalize == null) return;

        autoLocalize.textKey = key;
        autoLocalize.sheetTitle = MainMenuSheet;
        autoLocalize.OnValidate();
        autoLocalize.RefreshTextFromLocalization();
    }

    /// <summary>
    /// Configures button click event triggers.
    /// </summary>
    private void ConfigureButtonTriggers(GameObject button) {
        var eventTrigger = button.GetComponent<EventTrigger>() ?? button.AddComponent<EventTrigger>();
        eventTrigger.triggers.Clear();
        AddButtonTriggers(eventTrigger, OnMultiplayerMenuRequested);
    }

    /// <summary>
    /// Fixes navigation after input system is ready.
    /// </summary>
    private IEnumerator FixNavigationAfterInput(GameObject button) {
        yield return new WaitUntil(() => IH.acceptingInput);
        FixMultiplayerButtonNavigation(button);
    }

    /// <summary>
    /// Fixes keyboard/controller navigation for the multiplayer button.
    /// Ensures proper up/down navigation between menu buttons.
    /// </summary>
    private void FixMultiplayerButtonNavigation(GameObject buttonObject) {
        var multiplayerBtn = buttonObject.GetComponent<MenuButton>();
        if (multiplayerBtn == null) return;

        var startBtn = UM.mainMenuButtons.startButton;
        var optionsBtn = UM.mainMenuButtons.optionsButton;

        SetNavigation(startBtn, selectOnDown: multiplayerBtn);
        SetNavigation(optionsBtn, selectOnUp: multiplayerBtn);
        SetNavigation(multiplayerBtn, selectOnUp: startBtn);
    }

    /// <summary>
    /// Helper method to set navigation for a button.
    /// </summary>
    private void SetNavigation(MenuButton button, MenuButton? selectOnUp = null, MenuButton? selectOnDown = null) {
        if (button == null) return;

        var nav = button.navigation;
        if (selectOnUp != null) nav.selectOnUp = selectOnUp;
        if (selectOnDown != null) nav.selectOnDown = selectOnDown;
        button.navigation = nav;
    }

    private MenuButton AddOptionsEntry(MenuButton source, int offset, string key, UnityAction open) {
        var sourceRow = source.transform.parent;
        var row = Object.Instantiate(sourceRow, sourceRow.parent);
        row.name = key;
        row.SetSiblingIndex(sourceRow.GetSiblingIndex() + offset);
        return ConfigureOptionsEntry(row.GetComponentInChildren<MenuButton>(true), key, open);
    }

    private MenuButton ConfigureOptionsEntry(MenuButton entry, string key, UnityAction open) {
        ConfigureButtonLocalization(entry.gameObject, key);
        entry.GetComponent<EventTrigger>()?.triggers.RemoveAll(trigger =>
            trigger.eventID is EventTriggerType.Submit or EventTriggerType.PointerClick);
        entry.buttonType = MenuButton.MenuButtonType.Activate;
        entry.OnSubmitPressed = new UnityEvent();
        entry.OnSubmitPressed.AddListener(open);
        return entry;
    }

    private static void PositionSettingsEntry(MenuButton entry, float centre, MenuButton? neighbour) {
        var rect = (RectTransform) entry.transform;
        rect.sizeDelta = new Vector2(680, rect.sizeDelta.y);
        rect.anchoredPosition = new Vector2(centre, rect.anchoredPosition.y);
        if (rect.Find("Menu Button Text") is RectTransform label) {
            label.sizeDelta = new Vector2(-160, label.sizeDelta.y);
        }
        var nav = entry.navigation;
        nav.mode = Navigation.Mode.Explicit;
        nav.selectOnRight = centre < 0 ? neighbour : null;
        nav.selectOnLeft = centre > 0 ? neighbour : null;
        entry.navigation = nav;
    }

    private void OpenSettings(bool personal) {
        var entry = personal ? _personalSettingsButton : _roomSettingsButton;
        if (_roomSettingsLink == null || entry == null || _giftInterface is { IsOpen: true } ||
            (!personal && (!_netClient.IsConnected || RematchLocked)) || UM.menuState != MainMenuState.OPTIONS_MENU ||
            UM.uiState != UIState.PAUSED) return;
        _pauseSettings ??= new PauseSettingsMenu(UiGameObject!, _modSettings, _roomSettingsLink, _connectInterface,
            OpenBugReport);
        _pauseSettings.Open(UM.optionsMenuScreen.gameObject, entry, personal);
    }

    private void OpenBugReport(GameObject source) {
        if (_giftInterface is { IsOpen: true } || _bugReportMenu is { IsOpen: true }) return;
        _bugReportMenu ??= new BugReportMenu(UiGameObject!.transform, _modSettings);
        var transport = (_lastConnectionAttempt?.Transport ?? _connectInterface.ReportTransport) switch {
            TransportType.SteamRelay => "Steam relay",
            TransportType.Udp => "Direct IP",
            _ => "Matchmaking"
        };
        var role = _roomSettingsLink?.IsHosting() == true ? "Host" : "Guest";
        var connection = _netClient.ConnectionStatus switch {
            ClientConnectionStatus.Connected => $"{role} · {transport}",
            ClientConnectionStatus.Connecting => $"Connecting as {role.ToLowerInvariant()} · {transport}",
            _ when _lastConnectionAttempt is { } last => $"Offline · last attempt as {(last.Host ? "host" : "guest")} · {transport}",
            _ => $"Offline · selected {transport}"
        };
        var scene = SceneUtil.GetCurrentSceneName();
        var lastScene = SceneUtil.IsNonGameplayScene(scene) ? _lastGameplayScene : null;
        _bugReportMenu.Open(source, new BugReport(ModVersion.Short, GameVersion.Running ?? Application.version, connection,
            scene, lastScene, BugReportLog.Snapshot()), _coopSave?.FeedbackSession);
    }

    private void UpdateOptionsEntries() {
        var manager = UM;
        if (manager == null || manager.uiState != UIState.PAUSED ||
            manager.menuState != MainMenuState.OPTIONS_MENU) return;

        if (_giftSettingsButton == null) {
            var content = manager.optionsMenuScreen != null ? manager.optionsMenuScreen.transform.Find("Content") : null;
            if (content == null) return;
            var gameOptions = content.Find("GameOptions/GameOptionsButton")?.GetComponent<MenuButton>();
            var audioOptions = content.Find("AudioOptions/AudioOptionsButton")?.GetComponent<MenuButton>();
            if (gameOptions == null || audioOptions == null) return;
            _gameOptionsButton = gameOptions;
            _audioOptionsButton = audioOptions;

            _giftSettingsButton = AddOptionsEntry(gameOptions, 1, RosaryGiftsButtonKey, () => {
                if (!RematchLocked) _giftInterface?.OpenFromSettings();
            });
            _roomSettingsButton = AddOptionsEntry(gameOptions, 2, RoomSettingsButtonKey, () => OpenSettings(false));
            var personalButton = Object.Instantiate(gameOptions, _roomSettingsButton.transform.parent);
            personalButton.name = PersonalSettingsButtonKey;
            _personalSettingsButton = ConfigureOptionsEntry(personalButton, PersonalSettingsButtonKey, () => OpenSettings(true));
            PositionSettingsEntry(_roomSettingsButton, -350, _personalSettingsButton);
            SetNavigation(_giftSettingsButton, selectOnUp: gameOptions, selectOnDown: _roomSettingsButton);
            SetNavigation(_roomSettingsButton, selectOnUp: _giftSettingsButton, selectOnDown: audioOptions);
            _showOnlineOptions = null;
        }

        var online = _netClient.IsConnected && !RematchLocked;
        var personal = _personalSettingsButton!;
        var room = _roomSettingsButton!;
        if (_showOnlineOptions != online) {
            _showOnlineOptions = online;
            var selected = EventSystem.current?.currentSelectedGameObject;
            _giftSettingsButton.transform.parent.gameObject.SetActive(online);
            room.gameObject.SetActive(online);
            PositionSettingsEntry(personal, online ? 350 : 0, online ? room : null);
            SetNavigation(personal, selectOnUp: online ? _giftSettingsButton : _gameOptionsButton,
                selectOnDown: _audioOptionsButton);
            if (!online && (selected == _giftSettingsButton.gameObject || selected == room.gameObject)) {
                personal.Select();
            }
        }

        var first = online ? _giftSettingsButton : personal;
        var last = online ? room : personal;
        if (_gameOptionsButton.navigation.selectOnDown != first) {
            SetNavigation(_gameOptionsButton, selectOnDown: first);
        }
        if (_audioOptionsButton.navigation.selectOnUp != last) {
            SetNavigation(_audioOptionsButton, selectOnUp: last);
        }
    }

    private BattleReportView CurrentBattle => new(_netClient.IsConnected, EncounterDps.LastReport);

    private void UpdatePauseEntries() {
        var manager = UM;
        if (manager == null || manager.uiState != UIState.PAUSED || manager.menuState != MainMenuState.PAUSE_MENU ||
            manager.pauseMenuScreen == null) return;
        var battle = CurrentBattle;
        var canReturn = CanReturnFromPause;
        var online = _netClient.IsConnected;
        var showSave = (online || canReturn) && !RematchLocked;
        if (!online && !showSave && _quickEntry == null && _reportEntry == null && _handbookEntry == null &&
            _rematchEntry == null) return;

        var pause = manager.pauseMenuScreen;
        if (_pauseResume == null || !_pauseResume.transform.IsChildOf(pause.transform)) {
            _pauseResume = Array.Find(pause.GetComponentsInChildren<Selectable>(true),
                item => item.name == "ContinueButton") ?? pause.defaultHighlight;
        }
        var resume = _pauseResume;
        if (resume == null) return;
        var parent = resume.transform.parent;
        if (_pauseOptions == null || _pauseOptions.transform.parent != parent) {
            var target = parent.Find("OptionsButton")?.GetComponent<Selectable>() ?? resume.navigation.selectOnDown;
            if (target == null || target == resume || target == _quickEntry || target == _reportEntry ||
                target == _handbookEntry || target == _rematchEntry || target.transform.parent != parent) return;
            _pauseOptions = target;
        }
        var options = _pauseOptions;

        if ((showSave && _quickEntry == null) || (battle.Visible && _reportEntry == null) ||
            (online && (_handbookEntry == null || _rematchEntry == null))) {
            var template = manager.optionsMenuScreen?.transform.Find("Content/GameOptions/GameOptionsButton")
                ?.GetComponent<MenuButton>() ?? options as MenuButton ?? resume as MenuButton ??
                manager.optionsMenuScreen?.GetComponentInChildren<MenuButton>(true);
            if (template == null) return;
            if (_quickEntry == null) {
                _pauseEntryReturns = canReturn;
                _quickEntry = AddPauseEntry(template, options, canReturn ? ReturnRoomButtonKey : QuickSaveButtonKey,
                    OpenPauseSave);
            }
            if (online && _rematchEntry == null) {
                _rematchEntry = AddPauseEntry(template, options, RematchButtonKey, OpenRematch);
            }
            if (battle.Visible && _reportEntry == null) {
                _reportEntry = AddPauseEntry(template, options, ReportButtonKey, OpenBattleReport);
            }
            if (online && _handbookEntry == null) {
                _handbookEntry = AddPauseEntry(template, options, HandbookButtonKey, () => OpenHandbook(true));
            }
        }

        if (showSave && _pauseEntryReturns != canReturn) {
            _pauseEntryReturns = canReturn;
            ConfigureButtonLocalization(_quickEntry!.gameObject, canReturn ? ReturnRoomButtonKey : QuickSaveButtonKey);
        }
        var selected = EventSystem.current?.currentSelectedGameObject;
        if (selected != null && ((!showSave && _quickEntry != null && selected == _quickEntry.gameObject) ||
            (!battle.Visible && _reportEntry != null && selected == _reportEntry.gameObject) ||
            (!online && _rematchEntry != null && selected == _rematchEntry.gameObject) ||
            (!online && _handbookEntry != null && selected == _handbookEntry.gameObject))) {
            (showSave ? _quickEntry! : options).Select();
        }

        Selectable previous = resume;
        AddToNavigation(_quickEntry, showSave);
        AddToNavigation(_rematchEntry, online);
        AddToNavigation(_reportEntry, battle.Visible);
        AddToNavigation(_handbookEntry, online);
        Connect(previous, options);

        void AddToNavigation(MenuButton? entry, bool visible) {
            if (entry == null) return;
            if (entry.gameObject.activeSelf != visible) entry.gameObject.SetActive(visible);
            if (!visible) return;
            Connect(previous, entry);
            previous = entry;
        }

        static void Connect(Selectable above, Selectable below) {
            var down = above.navigation;
            if (down.selectOnDown != below) {
                down.selectOnDown = below;
                above.navigation = down;
            }
            var up = below.navigation;
            if (up.selectOnUp != above) {
                up.selectOnUp = above;
                below.navigation = up;
            }
        }
    }

    private MenuButton AddPauseEntry(MenuButton template, Selectable options, string key, UnityAction open) {
        var button = Object.Instantiate(template, options.transform.parent);
        button.gameObject.name = key;
        button.transform.SetSiblingIndex(options.transform.GetSiblingIndex());
        ((RectTransform) button.transform).sizeDelta = ((RectTransform) options.transform).sizeDelta;
        button.navigation = new Navigation { mode = Navigation.Mode.Explicit };
        button.interactable = true;
        return ConfigureOptionsEntry(button, key, open);
    }

    private void OpenPauseSave() {
        if (RematchLocked) return;
        if (_netClient.IsConnected && _quickEntry != null) {
            _quickSave?.Open(_quickEntry);
        } else if (CanReturnFromPause) {
            _returnAfterSave = _modSettings.LastRoom;
            GM.StartCoroutine(SaveBeforeRejoin());
        }
    }

    private void OpenHandbook(bool paused) {
        if (_handbook is { IsOpen: true } || _quickSave is { IsOpen: true } || _battleReport is { IsOpen: true } ||
            _bugReportMenu is { IsOpen: true } || _updateMenu is { IsOpen: true } || _coopSave?.SteelPending == true ||
            CoopMessageBox.IsOpen || _requestedSteamLobby != null || _returnAfterSave != null) return;
        var entry = paused ? _handbookEntry?.gameObject : _connectInterface.HandbookEntry;
        if (entry == null || !entry.activeInHierarchy || (paused && !_netClient.IsConnected)) return;
        _lobbyPromptUntil = -1;
        _handbook ??= new HandbookMenu(UiGameObject!.transform, _modSettings);
        _handbook.Open(entry, paused ? UM.pauseMenuScreen.gameObject : _connectInterface.MenuRoot, paused);
    }

    private void OpenBattleReport() {
        var battle = CurrentBattle;
        if (!battle.Visible || _reportEntry == null || _quickSave is { IsOpen: true } ||
            _giftInterface is { IsOpen: true }) return;
        _battleReport ??= new EncounterReportMenu(UiGameObject!.transform);
        _battleReport.Open(_reportEntry, battle.Report);
    }

    private void OnMultiplayerMenuRequested() {
        if (_openingMultiplayerMenu || _connectGroup.IsActive() || _updateMenu is { IsOpen: true }) return;
        // A gamepad starts from the top of the menu when it is opened from the main menu. Back from the save selection
        // it stays by the control that went there
        Logger.Info("Multiplayer menu requested from the title screen");
        PadNavigation.StartOver();
        MonoBehaviourUtil.Instance.StartCoroutine(GoToMultiplayerMenu());
    }

    private bool CanReturnFromPause => _netClient.ConnectionStatus == ClientConnectionStatus.NotConnected &&
        !RematchLocked && _coopSave?.SteelPending != true && _modSettings.LastRoom is { CanReturn: true } &&
        _returnAfterSave == null && _returningManager == null && CheatManager.AllowSaving &&
        !GM.IsInSceneTransition && !ScenePreloader.HasPendingOperations;

    private IEnumerator SaveBeforeRejoin() {
        var input = GM.inputHandler;
        var allowedPause = input.PauseAllowed;
        input.StopUIInput();
        try {
            yield return GM.ReturnToMainMenu(true, saved => {
                if (!saved) _returnAfterSave = null;
            });
        } finally {
            if (SceneUtil.GetCurrentSceneName() is not ("Menu_Title" or "Quit_To_Menu")) {
                _returnAfterSave = null;
                if (input != null) {
                    if (allowedPause) input.AllowPause();
                    input.StartUIInput();
                }
            }
        }
    }

    private void OnSteamLobbyJoinRequested(CSteamID lobbyId) {
        if (RematchLocked) {
            Notify(Lang.Pick("End the challenge before switching rooms.", "请先结束挑战再切换房间。"));
            return;
        }
        _handbook?.Close();
        _returnAfterSave = null;
        var scene = SceneUtil.GetCurrentSceneName();
        if (scene != "Quit_To_Menu" && !SceneUtil.IsNonGameplayScene(scene)) {
            _connectInterface.StartSteamJoin(lobbyId);
            return;
        }

        _requestedSteamLobby = lobbyId;
    }

    private void JoinRequestedRoomWhenReady() {
        if ((_requestedSteamLobby == null && _returnAfterSave == null) || SceneUtil.GetCurrentSceneName() != "Menu_Title" ||
            _openingMultiplayerMenu || _isSlotSelectionActive) return;

        if (_connectGroup.IsActive()) {
            if (_requestedSteamLobby is { } lobbyId) {
                _requestedSteamLobby = null;
                if (SteamManager.Lobby != lobbyId || _netClient.ConnectionStatus == ClientConnectionStatus.NotConnected) {
                    _connectInterface.JoinInvitedSteamLobby(lobbyId);
                }
            } else {
                var room = _returnAfterSave;
                _returnAfterSave = null;
                if (room == _modSettings.LastRoom) _connectInterface.RejoinLastRoom();
            }
            return;
        }

        if (UM is { menuState: MainMenuState.MAIN_MENU or MainMenuState.SAVE_PROFILES, IsFadingMenu: false } ui &&
            ui.inputModule != null && IH is { acceptingInput: true } && EventSystem.current != null) {
            PadNavigation.StartOver();
            MonoBehaviourUtil.Instance.StartCoroutine(GoToMultiplayerMenu());
        }
    }

    #endregion

    #region Menu Navigation

    /// <summary>
    /// Coroutine to transition from main menu to multiplayer connection menu.
    /// </summary>
    private IEnumerator GoToMultiplayerMenu() {
        var ui = UM;
        var input = IH;
        if (_openingMultiplayerMenu || ui == null || input == null || ui.inputModule == null ||
            EventSystem.current == null) yield break;

        var scene = SceneUtil.GetCurrentSceneName();
        _openingMultiplayerMenu = true;
        try {
            input.StopUIInput();
            switch (ui.menuState) {
                case MainMenuState.MAIN_MENU:
                    if (ui.gameTitle != null) ui.StartCoroutine(ui.FadeOutSprite(ui.gameTitle));
                    if (ui.subtitleFSM != null) {
                        ui.subtitleFSM.SendEvent("FADE OUT");
                    } else {
                        Logger.Warn("The line under the title of the main menu is gone: the menu manager is a stale one");
                    }
                    if (ui.mainMenuScreen != null) yield return ui.StartCoroutine(ui.FadeOutCanvasGroup(ui.mainMenuScreen));
                    break;
                case MainMenuState.SAVE_PROFILES:
                    yield return ui.StartCoroutine(ui.HideSaveProfileMenu(false));
                    break;
            }
        } finally {
            _openingMultiplayerMenu = false;
            if (ui != null && ui == UM && scene == SceneUtil.GetCurrentSceneName() && input != null && input == IH &&
                ui.inputModule != null && EventSystem.current != null) {
                input.StartUIInput();
            }
        }

        if (ui != null && ui == UM && scene == SceneUtil.GetCurrentSceneName()) {
            ShowMultiplayerMenu();
            Logger.Info("Multiplayer menu opened");
        }
    }

    /// <summary>
    /// Shows the multiplayer connection interface.
    /// </summary>
    private void ShowMultiplayerMenu() {
        _connectGroup.SetActive(true);
        _connectInterface.SetMenuActive(true);
        RefreshUpdateLabel();
        if (_requestedSteamLobby == null && _returnAfterSave == null) _lobbyPromptUntil = Time.unscaledTime + 4f;
    }

    /// <summary>
    /// Hides the multiplayer connection interface.
    /// </summary>
    private void HideMultiplayerMenu() {
        _handbook?.Close();
        _updateMenu?.Close();
        _bugReportMenu?.Close();
        _connectGroup.SetActive(false);
        _connectInterface.SetMenuActive(false);
    }

    /// <summary>
    /// Coroutine to transition from multiplayer menu to save selection screen.
    /// </summary>
    private IEnumerator GoToSaveMenu(Action<bool> selection, RoomJoin? join) {
        HideMultiplayerMenu();

        // No HideCurrentMenu first - that was why a gamepad could move between the saves and never open one. It only
        // knows the menus under the main one. For the main menu, which is what the game still believes is showing
        // behind the multiplayer one, it marks the menus as fading and returns without ever taking the mark down
        // again. The game's menu input module drops every confirm and every cancel while that mark is up, and moving
        // is the one thing it does not check the mark for. GoToProfileMenu hides whatever it is coming from by
        // itself, and leaves the main menu out of HideCurrentMenu for exactly this reason.

        // Safety check before verifying game UI state
        if (UM != null) {
            yield return UM.GoToProfileMenu();
            if (selection != _saveSlotSelectedAction || !_isSlotSelectionActive) yield break;
            OverrideSaveMenuBackButton();

            // Only now, because the game takes input away for the whole of the way in and gives it back at the end
            _saveMenuAwaitingChoice = true;

            // Which event system drives this screen decides whether a gamepad can open a save at all. The game's own
            // one asks the gamepad properly; a plain Unity one does not treat the confirm the same way, and this is
            // the screen where a gamepad could move between saves but not open one. Which of the two ends up in
            // charge cannot be told from the code alone, so it is written into the log rather than guessed at.
            var eventSystem = EventSystem.current;
            Logger.Info(
                "Save selection is driven by " +
                (eventSystem == null
                    ? "no event system at all"
                    : $"'{eventSystem.gameObject.name}' using " +
                      $"{eventSystem.currentInputModule?.GetType().Name ?? "no input module"}")
            );

            // That answered which event system is in charge, and the gamepad still cannot open a save with it. The
            // game's own menu ends this screen by highlighting a slot and turning UI input back on, so the next
            // thing to know is whether either actually took: a gamepad confirm needs something selected to send to,
            // and the action it sends. Both are read here rather than reasoned about from the code, which has now
            // been wrong about this three times.
            var selected = eventSystem == null ? null : eventSystem.currentSelectedGameObject;
            var submit = IH.inputActions?.MenuSubmit;
            Logger.Info(
                $"Save selection has '{selected?.name ?? "nothing"}' selected, " +
                $"MenuSubmit is {(submit == null ? "unreadable" : submit.Enabled ? "enabled" : "disabled")}, " +
                $"menus marked as fading: {UM.IsFadingMenu}"
            );
            if (join != null && join == _connectInterface.CurrentJoin) {
                var slot = join.TakeSlot();
                if (slot > 0) yield return ChooseReturnSlot(join, slot);
            }
        } else {
            Logger.Error("UIManager instance is null, cannot go to profile menu");
            _isSlotSelectionActive = false;
        }
    }

    private IEnumerator ChooseReturnSlot(RoomJoin join, int slot) {
        SaveSlotButton[] buttons = [UM.slotOne, UM.slotTwo, UM.slotThree, UM.slotFour];
        var button = Array.Find(buttons, item => item != null && item.SaveSlotIndex == slot);
        while (button != null && button.isActiveAndEnabled && button.IsInteractable() &&
               _saveMenuAwaitingChoice && _isSlotSelectionActive && _netClient.IsConnected &&
               _coopSave?.SteelPending != true && !CoopMessageBox.IsOpen && join == _connectInterface.CurrentJoin &&
               join.CanSubmit && UM.menuState == MainMenuState.SAVE_PROFILES && EventSystem.current != null) {
            var threads = button.saveStats?.IsBlackThreadInfected == true ? button.blackThreadImpactsLeft : 0;
            _submittingReturnSlot = true;
            try {
                button.OnSubmit(new BaseEventData(EventSystem.current));
            } finally {
                _submittingReturnSlot = false;
            }
            // Only repeat native black-thread impacts. A save warning always needs the player's next press.
            if (threads <= 0 || button.blackThreadImpactsLeft >= threads) yield break;
            yield return new WaitForSeconds(.55f);
        }
    }

    private bool _submittingReturnSlot;

    internal void OnSlotInput() {
        if (!_submittingReturnSlot) _connectInterface?.CurrentJoin?.CancelAutomation();
    }

    /// <summary>
    /// Overrides the save menu back button to return to multiplayer menu.
    /// </summary>
    private void OverrideSaveMenuBackButton() {
        var backButton = FindSaveMenuBackButton();
        if (backButton == null) return;

        var eventTrigger = backButton.GetComponent<EventTrigger>();
        if (eventTrigger == null) return;

        _originalBackTriggers = eventTrigger.triggers;
        eventTrigger.triggers = [];
        
        AddButtonTriggers(eventTrigger, OnSaveMenuBackPressed);
    }

    /// <summary>
    /// Finds the back button in the save profile menu.
    /// </summary>
    private GameObject? FindSaveMenuBackButton() {
        var backButton = UM.saveProfileControls?.gameObject.FindGameObjectInChildren(BackButtonName);
        if (backButton == null) {
            Logger.Info("Save profiles back button not found");
        }
        return backButton;
    }

    /// <summary>
    /// Handles back button press in save menu.
    /// </summary>
    private void OnSaveMenuBackPressed() {
        _saveMenuAwaitingChoice = false;
        UnregisterSaveSlotHooks();
        _isSlotSelectionActive = false;
        _saveSlotSelectedAction?.Invoke(false);
        
        MonoBehaviourUtil.Instance.StartCoroutine(GoToMultiplayerMenu());
        RestoreSaveMenuBackButton();
    }

    /// <summary>
    /// Restores original back button behavior for save menu.
    /// </summary>
    private void RestoreSaveMenuBackButton() {
        var backButton = FindSaveMenuBackButton();
        var eventTrigger = backButton?.GetComponent<EventTrigger>();
        if (eventTrigger != null) {
            eventTrigger.triggers = _originalBackTriggers;
        }
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// Adds click and submit triggers to a button.
    /// </summary>
    private void AddButtonTriggers(EventTrigger eventTrigger, Action action) {
        AddTrigger(eventTrigger, EventTriggerType.Submit, action);
        AddTrigger(eventTrigger, EventTriggerType.PointerClick, action);
    }

    /// <summary>
    /// Adds a single trigger to an EventTrigger component.
    /// </summary>
    private void AddTrigger(EventTrigger eventTrigger, EventTriggerType triggerType, Action action) {
        var entry = new EventTrigger.Entry { eventID = triggerType };
        entry.callback.AddListener(_ => action.Invoke());
        eventTrigger.triggers.Add(entry);
    }

    /// <summary>
    /// Checks for hotkey presses to exit multiplayer menu, and keeps the menu moved around with a gamepad.
    /// Called every frame by Unity's update system.
    /// </summary>
    private void CheckKeyBinds() {
        _notices?.Tick();
        _chat?.Tick(EnteringCommand, _notices?.Height ?? 0f);
        var waiting = _connectGroup.IsActive() && _connectInterface.ShowsWaitingRoom && _netClient.IsConnected;
        if (_commands != null && _commands.Tick(_netClient.IsConnected, waiting,
            (_connectGroup.IsActive() && !waiting) || CoopMessageBox.IsOpen || RematchLocked ||
            _rematch is { IsOpen: true } ||
            _quickSave is { IsOpen: true } || _coopSave?.SteelPending == true || _updateMenu is { IsOpen: true } ||
            _bugReportMenu is { IsOpen: true } || _battleReport is { IsOpen: true } || _handbook is { IsOpen: true } ||
            _giftInterface is { IsOpen: true } || _pauseSettings is { IsOpen: true })) return;
        if (_requestedSteamLobby != null || _returnAfterSave != null) {
            _handbook?.Close();
            _updateMenu?.Close();
        }
        JoinRequestedRoomWhenReady();
        if (_quickSave != null && (_coopSave?.SteelPending == true || _quickSave.ShowsSteel)) {
            if (!_quickSave.ShowsSteel) {
                _rematch?.Close();
                _handbook?.Close();
                _battleReport?.Close();
                _updateMenu?.Close();
                _bugReportMenu?.Close();
                _pauseSettings?.Close();
                if (_giftInterface?.IsOpen == true) _giftInterface.Reset();
                _commands?.Close();
            }
            _quickSave.Tick(_netClient.IsConnected, false, null);
            return;
        }
        if (TickRematch()) return;
        if (_pauseSettings is { IsOpen: true } && ((!_pauseSettings.IsPersonal && (!_netClient.IsConnected || RematchLocked)) ||
            UM == null || UM.uiState != UIState.PAUSED || UM.menuState != MainMenuState.OPTIONS_MENU)) {
            _updateMenu?.Close();
            _bugReportMenu?.Close();
            _pauseSettings.Close();
        }
        if (_handbook is { IsOpen: true }) {
            _handbook.Tick(_netClient.IsConnected);
            return;
        }
        CheckForUpdates();
        if (_updateMenu is { IsOpen: true }) {
            _updateMenu.Tick();
            return;
        }
        if (_bugReportMenu is { IsOpen: true }) {
            if (_bugReportMenu.SourceVisible) _bugReportMenu.Tick();
            else _bugReportMenu.Close();
            return;
        }
        if (_battleReport is { IsOpen: true }) {
            var battle = CurrentBattle;
            if (battle.Visible && !CoopMessageBox.IsOpen) _battleReport.Tick(battle.Report);
            else _battleReport.Close();
            return;
        }
        if (!RematchLocked && _quickSave is not { IsOpen: true }) _giftInterface?.Tick();
        UpdatePauseEntries();
        if (!RematchLocked) {
            _quickSave?.Tick(_netClient.IsConnected, _giftInterface is { IsOpen: true } || _pauseSettings is { IsOpen: true } ||
                EnteringCommand || _connectInterface.PersonalTextInputActive || CoopMessageBox.IsOpen, _quickEntry);
        }
        if (_pauseSettings is { IsOpen: true } && _giftInterface is not { IsOpen: true }) {
            _pauseSettings.Tick();
        }
        UpdateOptionsEntries();
        if (!_connectGroup.IsActive()) {
            return;
        }

        var actions = InputHandler.Instance.inputActions;
        if (Input.GetKeyDown(KeyCode.Escape) || actions.Pause.WasPressed) {
            if (!PadNavigation.StopTyping() && !_connectInterface.TryGoBack()) {
                HandlePauseKey();
            }

            return;
        }

        // A gamepad moves around this menu the way it moves around the game's own, which needs something selected to
        // move from (see PadNavigation)
        PadNavigation.KeepSelection(UiGameObject!.transform);
        if ((Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) &&
            EventSystem.current?.currentSelectedGameObject is { } selected &&
            selected.transform.IsChildOf(_connectInterface.HandbookEntry.transform)) {
            OpenHandbook(false);
            return;
        }

        // The back button of a gamepad first stops typing into a text box, then closes what the menu closes with it,
        // and otherwise leaves the menu, as the pause key does
        if (actions.MenuCancel.WasPressed && !PadNavigation.StopTyping() && !_connectInterface.TryGoBack()) {
            HandlePauseKey();
        }
    }

    /// <summary>
    /// Handles pause key press to return to main menu.
    /// </summary>
    private void HandlePauseKey() {
        // UIGoToMainMenu hides the menu it is leaving by itself. Hiding it here as well did nothing for the main menu,
        // which is what the game believes is behind this one, except leave the menus marked as fading for good - and
        // with that mark up, the main menu took no confirm from a gamepad or a keyboard at all.
        _connectInterface.CancelReturnAttempt();
        UM.UIGoToMainMenu();
        HideMultiplayerMenu();
    }

    #endregion
}
