using System;
using System.Collections.Generic;
using System.Globalization;
using SSMP.Animation.Effects;
using SSMP.Api.Server;
using SSMP.Game.Client;
using SSMP.Game.Client.Save;
using SSMP.Game.Client.Skin;
using SSMP.Game.Settings;
using SSMP.Ui.Util;
using SSMP.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SSMP.Ui.Component;

/// <summary>
/// What the settings page needs for the choices that the host of a server makes for everyone in it: the settings the
/// server this game is connected to sent, whether this game runs the server and whether it is connected to one, and
/// how a change of the host's reaches everyone.
/// </summary>
/// <param name="joined">The settings of the server this game is connected to, as that server sent them.</param>
/// <param name="isHosting">Whether this game runs the server.</param>
/// <param name="isConnected">Whether this game is connected to a server, its own or another's.</param>
/// <param name="sendToAll">Sends the settings of the server this game runs to everyone connected to it.</param>
internal sealed class RoomSettingsLink(
    IServerSettings joined,
    Func<bool> isHosting,
    Func<bool> isConnected,
    Action sendToAll
) {
    /// <inheritdoc cref="RoomSettingsLink"/>
    public IServerSettings Joined { get; } = joined;

    /// <inheritdoc cref="RoomSettingsLink"/>
    public Func<bool> IsHosting { get; } = isHosting;

    /// <inheritdoc cref="RoomSettingsLink"/>
    public Func<bool> IsConnected { get; } = isConnected;

    /// <inheritdoc cref="RoomSettingsLink"/>
    public Action SendToAll { get; } = sendToAll;

    internal Func<string>? SteelCheckpoint { get; set; }
}

internal class SettingsPanel : IRootedComponent {
    /// <summary>The root GameObject for this panel.</summary>
    private GameObject GameObject { get; }

    /// <inheritdoc />
    public GameObject Root => GameObject;

    private readonly RectTransform _pages;
    private readonly GameObject _categoryMenu;
    private readonly NativeMenuAction[] _categories;
    private readonly Text _pageTitle;
    private Page _lobbyPage;
    private bool _personalMounted;
    private int _endEditFrame = -1;

    internal bool PersonalTextInputActive => _personalMounted &&
        (_cloakCodeField.isFocused || _endEditFrame == Time.frameCount);

    /// <summary>The settings of this machine, which this page changes.</summary>
    private readonly Game.Settings.ModSettings _modSettings;

    private readonly NativeMenuOption _mapOutlineAction;
    private readonly Text _outlineNoteText;

    /// <summary>
    /// The page of this player's own choices, which scrolls down where it is taller than the panel.
    /// </summary>
    private readonly RectTransform _ownContent;
    private readonly RectTransform _mapArea;
    private readonly RectTransform _enemyArea;
    private readonly RectTransform _teammateArea;
    private readonly NativeMenuOption _checkUpdates, _updatePrompt, _installedChanges;
    private readonly NativeMenuOption _pingAction;

    /// <summary>This player's Hornet, who sits on the bottom of the menu while this page is open.</summary>
    private readonly SittingPreview _preview;
    private readonly SittingPreview _outfitPreview;

    private readonly NativeMenuOption _healthBarsAction;
    private readonly NativeMenuOption _dpsAction;
    private readonly NativeMenuOption _vitalsAction;

    private readonly NativeMenuOption _teammateEffectAction;

    /// <summary>The note under those buttons.</summary>
    private readonly Text _teammateNoteText;

    /// <summary>Which part of the page is shown.</summary>
    private Page _page;

    private readonly NativeMenuAction _ownTabAction;

    private readonly NativeMenuAction _cloakTabAction;

    private readonly GameObject _cloakSection;
    private readonly RectTransform _cloakContent;
    private readonly RectTransform _hatRow;
    private readonly NativeMenuOption _hatOption;
    private readonly RectTransform _cloakHeadRow;
    private readonly RectTransform _cloakPresetRow;
    private readonly RectTransform _hueRow;
    private readonly RectTransform _lightRow;
    private readonly RectTransform _codeRow;

    private readonly Text _cloakStatusText;

    private readonly Text _cloakNoteText;

    private readonly NativeMenuAction _cloakOwnAction;

    /// <summary>The swatch of each colour of <see cref="CloakPalette.Presets"/>, in the same order.</summary>
    private readonly List<(Button Button, Image Image)> _cloakSwatches = [];

    /// <summary>
    /// The strip of every hue that the cloak may be given and the strip of how light it is, from black to white, with
    /// the picture of each; that of the second is drawn again for each hue.
    /// </summary>
    private readonly ColourStrip _hueStrip;
    private readonly ColourStrip _lightStrip;
    private readonly Texture2D _lightTexture;
    private readonly Color32[] _lightPixels = new Color32[LightTexels];

    /// <summary>The hue and saturation that the strip of how light the cloak is was last drawn for.</summary>
    private (float Hue, float Saturation)? _lightDrawnFor;

    private int? _linkedPreset;

    /// <summary>The box that takes the code of a colour, and the swatch beside it of the colour chosen.</summary>
    private readonly InputField _cloakCodeField;
    private readonly Image _cloakChosenImage;

    /// <summary>
    /// Whether a code is being typed into the box, and the colour that the cloak was drawn in as it began, or null for
    /// its own, which the escape key goes back to.
    /// </summary>
    private bool _codeTyping;
    private Color? _colourBeforeCode;

    /// <summary>
    /// The hue, saturation and lightness of the colour of the cloak, as the strips show it, each from 0 to 1. They are
    /// kept apart from the colour, which has no hue while it is grey, black or white: a strip moved there keeps the hue
    /// it had.
    /// </summary>
    private float _hue;
    private float _saturation = 1f;
    private float _lightness = 0.5f;

    private Color32? _stripColour;

    /// <summary>The boxes of this player's own choices, shown together.</summary>
    private readonly List<GameObject> _ownSections = [];

    private readonly Action _updateMenuChrome;
    internal bool ShowingRoom => !_personalMounted && _page == Page.Room;

    private readonly RoomSettingsView _roomView;

    /// <summary>Tracks the panel's own active state.</summary>
    private bool _activeSelf;

    /// <summary>Parent component group for visibility management.</summary>
    private readonly ComponentGroup _componentGroup;

    private const float NoteHeight = 26f;
    private const float SectionGap = 14f;

    private const float RowHeight = 28f;

    /// <summary>How wide the bar at the right of a page that scrolls is, which shows only while it can scroll.</summary>
    private const float ScrollbarWidth = 6f;

    /// <summary>How tall each strip of the cloak's colour is.</summary>
    private const float StripHeight = 22f;

    /// <summary>How many colours each strip is drawn with, from one end to the other.</summary>
    private const int HueTexels = 128;
    private const int LightTexels = 64;

    private const float OutlineNoteTop = 34f;

    /// <summary>
    /// How much room the choices about enemies take: a switch over a line or two saying what it does.
    /// </summary>
    private const float EnemySectionHeight = 74f;

    /// <summary>
    /// How far below the top of its box the note under the choice of the other players' effects begins.
    /// </summary>
    private const float TeammateNoteTop = RowHeight + 34f;

    /// <summary>
    /// How much room the choices of the room take, in the place of this player's own choices, which scroll.
    /// </summary>
    private const float RoomSectionHeight = 270f;

    /// <summary>
    /// Height of the panel. Less than that of the waiting room, so that it ends above the feedback text of the menu
    /// as well.
    /// </summary>
    public const float Height = NoteHeight + SectionGap + RoomSectionHeight;

    private static readonly Color Muted = new(0.75f, 0.75f, 0.75f, 1f);

    /// <param name="parent">The component group of the menu.</param>
    /// <param name="position">Where the page goes.</param>
    /// <param name="size">How large it is.</param>
    /// <param name="modSettings">The settings of this machine.</param>
    /// <param name="menu">The menu the page is in, on whose bottom edge this player's Hornet sits.</param>
    /// <param name="username">The name that this player goes by, as it stands in the menu.</param>
    /// <param name="openUpdates">Opens the release notes and optionally checks for updates.</param>
    /// <param name="updateMenuChrome">Refreshes the shared heading and footer when entering or leaving room settings.</param>
    public SettingsPanel(
        ComponentGroup parent,
        Vector2 position,
        Vector2 size,
        Game.Settings.ModSettings modSettings,
        RectTransform menu,
        Func<string> username,
        Action<bool> openUpdates,
        Action updateMenuChrome
    ) {
        _modSettings = modSettings;
        _updateMenuChrome = updateMenuChrome;
        _preview = SittingPreview.Create(menu, username);
        var previewRect = (RectTransform) _preview.transform;
        previewRect.anchoredPosition += new Vector2(-125f, 0f);
        GameObject = new GameObject("SettingsPanel");
        var rect = GameObject.AddComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(position.x / 1920f, position.y / 1080f);
        rect.sizeDelta = size;
        rect.pivot = new Vector2(0.5f, 1f);
        _pages = new GameObject("SettingsPages", typeof(RectTransform)).GetComponent<RectTransform>();
        StretchUnder(_pages, rect, 0f);
        _outfitPreview = SittingPreview.Create(_pages, username, 2.5f);
        var outfitRect = (RectTransform) _outfitPreview.transform;
        outfitRect.anchorMin = outfitRect.anchorMax = new Vector2(.5f, .5f);
        outfitRect.anchoredPosition = new Vector2(-232f, 20f);

        var categories = new GameObject("Settings Categories", typeof(RectTransform)).GetComponent<RectTransform>();
        StretchUnder(categories, _pages, 0f);
        _categoryMenu = categories.gameObject;
        _categories = [
            CreateCategory(categories, Page.Own, 0f),
            CreateCategory(categories, Page.Cloak, 67f),
            CreateCategory(categories, Page.Room, 134f)
        ];
        _pageTitle = NativeMenuAction.CreateLabel(_pages, "Settings page title", "", 24);
        _pageTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
        _pageTitle.rectTransform.anchorMax = Vector2.one;
        PlaceInRow(_pageTitle.gameObject, 0f, NoteHeight);

        _ownTabAction = CreateAction(
            _pages,
            "OwnTab",
            PageTitle(Page.Own),
            new Vector2(0.03f, 1f),
            new Vector2(0.48f, 1f),
            () => ShowPage(Page.Own)
        );
        PlaceInRow(_ownTabAction.Root, 1f, NoteHeight - 2f);

        _cloakTabAction = CreateAction(
            _pages,
            "CloakTab",
            PageTitle(Page.Cloak),
            new Vector2(0.52f, 1f),
            new Vector2(0.97f, 1f),
            () => ShowPage(Page.Cloak)
        );
        PlaceInRow(_cloakTabAction.Root, 1f, NoteHeight - 2f);

        var ownArea = CreatePageArea("OwnSettings");
        _ownSections.Add(ownArea.gameObject);
        _ownContent = CreateScrollingPage(ownArea);

        var mapArea = CreateSection("MapSettings", 0f, OutlineNoteTop, _ownContent);
        _mapArea = (RectTransform) mapArea;

        _mapOutlineAction = CreateToggleRow(mapArea, "MapOutline",
            Lang.Pick("Outline my map icon", "本人地图头像描边"), 0f, on => _modSettings.OutlineOwnMapIcon = on);

        _outlineNoteText = WaitingRoomPanel.CreateLabel(
            mapArea,
            "OutlineNote",
            Lang.Pick("Names match the visible cloaks. Map icons use each player's chosen colour.",
                "昵称跟随画面中的斗篷颜色。地图头像按各自选择的斗篷颜色描边。"),
            new Vector2(0.03f, 1f),
            new Vector2(0.97f, 1f),
            Vector2.zero,
            new Vector2(0f, -OutlineNoteTop),
            13,
            Muted,
            TextAnchor.UpperLeft
        );

        var enemyArea = CreateSection("EnemySettings", 0f, EnemySectionHeight + RowHeight, _ownContent);
        _enemyArea = (RectTransform) enemyArea;

        _healthBarsAction = CreateToggleRow(enemyArea, "HealthBars", Lang.Pick("Enemy health bars", "怪物血条"), 0f,
            on => _modSettings.ShowEnemyHealthBars = on);

        WaitingRoomPanel.CreateLabel(
            enemyArea,
            "HealthBarsNote",
            Lang.Pick(
                "A bar over each enemy that was hit, and a boss's bar along the bottom of the screen.",
                "被打过的怪头上显示血条，首领的血条显示在屏幕底部。"
            ),
            new Vector2(0.03f, 1f),
            new Vector2(0.97f, 1f),
            new Vector2(0f, EnemySectionHeight - 34f),
            new Vector2(0f, -34f),
            13,
            Muted,
            TextAnchor.UpperLeft
        );

        _dpsAction = CreateToggleRow(enemyArea, "EncounterDps", Lang.Pick("Boss & arena DPS", "首领战与竞技场 DPS"),
            EnemySectionHeight, on => _modSettings.ShowEncounterDps = on);

        var teammateArea = CreateSection("TeammateSettings", 0f, TeammateNoteTop, _ownContent);
        _teammateArea = (RectTransform) teammateArea;

        _vitalsAction = CreateOptionRow(teammateArea, "TeammateVitals",
            Lang.Pick("Teammate health and silk", "队友生命与灵丝"), 0f,
            [Lang.Pick("Always", "始终显示"), Lang.Pick("In combat", "仅战斗"), Lang.Pick("Low health", "仅低血量"),
                Lang.Pick("Off", "关闭")], index => {
                    _modSettings.TeammateVitals = (VitalsMode) index;
                    _modSettings.Save();
                    Refresh();
                });
        _teammateEffectAction = CreateOptionRow(teammateArea, "TeammateEffects", Lang.Pick("Teammate effects", "队友特效"),
            RowHeight, [Lang.Pick("Normal", "正常"), Lang.Pick("Faint", "淡化"), Lang.Pick("Fainter", "很淡")], index => {
                _modSettings.TeammateEffects = TeammateEffects.Choices[index].Name;
                _modSettings.Save();
                Refresh();
            });

        _teammateNoteText = WaitingRoomPanel.CreateLabel(
            teammateArea,
            "TeammateEffectsNote",
            "",
            new Vector2(0.03f, 1f),
            new Vector2(0.97f, 1f),
            new Vector2(0f, TeammateNoteTop - RowHeight),
            new Vector2(0f, -TeammateNoteTop),
            13,
            Muted,
            TextAnchor.UpperLeft
        );

        var pingArea = CreateSection("NetworkSettings", 0f, NetworkHeight, _ownContent);
        _pingAction = CreateToggleRow(pingArea, "DisplayPing",
            Lang.Pick("Show latency and packet loss", "显示延迟和丢包率"), 0f, on => _modSettings.DisplayPing = on);

        _checkUpdates = CreateToggleRow(pingArea, "CheckUpdates", Lang.Pick("Check for updates automatically", "自动检查更新"),
            RowHeight + SectionGap, on => _modSettings.CheckModUpdates = on);
        _updatePrompt = CreateToggleRow(pingArea, "UpdatePrompt", Lang.Pick("New version prompt", "新版本弹窗提醒"),
            2 * RowHeight + SectionGap, on => _modSettings.ShowUpdatePrompt = on);
        _installedChanges = CreateToggleRow(pingArea, "InstalledChanges", Lang.Pick("Show notes after updating", "更新后展示日志"),
            3 * RowHeight + SectionGap, on => _modSettings.ShowInstalledChanges = on);
        var check = CreateAction(pingArea, "CheckNow", Lang.Pick("Check now", "手动检查更新"),
            new Vector2(.03f, 1f), new Vector2(.48f, 1f), () => openUpdates(true));
        var notes = CreateAction(pingArea, "ReleaseNotes", Lang.Pick("Release notes", "查看更新日志"),
            new Vector2(.52f, 1f), new Vector2(.97f, 1f), () => openUpdates(false));
        PlaceInRow(check.Root, NetworkHeight - RowHeight, RowHeight);
        PlaceInRow(notes.Root, NetworkHeight - RowHeight, RowHeight);

        _roomView = new RoomSettingsView(_pages, modSettings, () => TryGoBack());
        _roomView.Root.anchoredPosition = new Vector2(0f, 540f - position.y + size.y / 2f);

        var cloakArea = CreatePageArea("CloakSettings");
        _cloakSection = cloakArea.gameObject;
        _cloakContent = CreateScrollingPage(cloakArea);

        _hatRow = CreateRow(_cloakContent, "HatRow", RowHeight);
        _hatOption = CreateOptionRow(_hatRow, "Hat", Lang.Pick("Hat", "帽子"), 0f,
            [Lang.Pick("None", "不戴帽子"), Lang.Pick("Meituan", "美团"), Lang.Pick("Ele.me", "饿了么"),
                Lang.Pick("JD", "京东"), Lang.Pick("SF Express", "顺丰")], index => {
                    CloakColours.ChooseHat((CourierHat) index);
                    RefreshCloak();
                });

        _cloakHeadRow = CreateRow(_cloakContent, "CloakHead", RowHeight);
        WaitingRoomPanel.CreateLabel(
            _cloakHeadRow,
            "CloakLabel",
            Lang.Pick("Current colour", "当前配色"),
            new Vector2(0.03f, 1f),
            new Vector2(0.40f, 1f),
            new Vector2(0f, RowHeight),
            Vector2.zero,
            14,
            Color.white,
            TextAnchor.MiddleLeft
        );

        _cloakStatusText = WaitingRoomPanel.CreateLabel(
            _cloakHeadRow,
            "CloakStatus",
            "",
            new Vector2(0.40f, 1f),
            new Vector2(0.97f, 1f),
            new Vector2(0f, RowHeight),
            Vector2.zero,
            13,
            Muted,
            TextAnchor.MiddleRight
        );

        _cloakPresetRow = CreateRow(_cloakContent, "CloakPresets", RowHeight);
        _cloakOwnAction = CreateAction(
            _cloakPresetRow,
            "CloakOwn",
            Lang.Pick("Original", "原版红"),
            new Vector2(0.03f, 1f),
            new Vector2(0.17f, 1f),
            () => ChooseCloak(null)
        );
        PlaceInRow(_cloakOwnAction.Root, 0f, RowHeight);

        for (var i = 0; i < CloakPalette.Presets.Length; i++) {
            Color colour = CloakColours.ToColor(CloakPalette.Presets[i].Palette.Main);
            var slot = 0.78f / CloakPalette.Presets.Length;
            var left = 0.19f + slot * i;

            var swatch = WaitingRoomPanel.CreateButton(
                _cloakPresetRow,
                $"Cloak{CloakPalette.Presets[i].English}",
                "",
                new Vector2(left + 0.009f, 1f),
                new Vector2(left + slot - 0.009f, 1f),
                Color.white,
                () => ChooseCloak(colour),
                out var swatchImage,
                out _
            );
            PlaceInRow(swatch, 0f, RowHeight);
            _cloakSwatches.Add((swatch.GetComponent<Button>(), swatchImage));
        }

        _hueRow = CreateRow(_cloakContent, "CloakHueRow", StripHeight);
        _hueStrip = CreateStrip(_hueRow, "CloakHue", Lang.Pick("Hue", "色相"), HueTexture());
        _hueStrip.onValueChanged.AddListener(ChooseHue);

        _lightTexture = new Texture2D(LightTexels, 1, TextureFormat.RGBA32, false) {
            name = "SSMP cloak lightness",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        _lightRow = CreateRow(_cloakContent, "CloakLightRow", StripHeight);
        _lightStrip = CreateStrip(_lightRow, "CloakLight", Lang.Pick("Shade", "深浅"), _lightTexture);
        _lightStrip.onValueChanged.AddListener(ChooseLightness);

        _hueStrip.Settled = _lightStrip.Settled = CloakColours.Settle;

        _codeRow = CreateRow(_cloakContent, "CloakCodeRow", RowHeight);
        WaitingRoomPanel.CreateLabel(
            _codeRow,
            "CloakCodeLabel",
            Lang.Pick("Code", "色号"),
            new Vector2(0.03f, 1f),
            new Vector2(0.19f, 1f),
            new Vector2(0f, RowHeight),
            Vector2.zero,
            13,
            Muted,
            TextAnchor.MiddleLeft
        );

        _cloakCodeField = CreateCodeField(_codeRow, 0f);
        _cloakCodeField.onValueChanged.AddListener(text => {
            if (!_codeTyping) {
                _codeTyping = true;
                _colourBeforeCode = CloakColours.Chosen;
            }

            if (ReadCode(text, false) is { } colour) {
                ChooseCode(colour);
            }
        });
        _cloakCodeField.onEndEdit.AddListener(text => {
            if (_personalMounted) {
                _endEditFrame = Time.frameCount;
            }
            if (_cloakCodeField.wasCanceled) {
                if (_codeTyping) {
                    CloakColours.Choose(_colourBeforeCode);
                }
            } else if (ReadCode(text, true) is { } colour) {
                ChooseCode(colour);
            }

            _codeTyping = false;
            RefreshCloak();
        });

        var chosenSwatch = new GameObject("CloakChosen");
        var chosenRect = chosenSwatch.AddComponent<RectTransform>();
        chosenRect.anchorMin = new Vector2(0.52f, 1f);
        chosenRect.anchorMax = new Vector2(0.62f, 1f);
        chosenRect.offsetMin = new Vector2(0f, -RowHeight);
        chosenRect.offsetMax = Vector2.zero;
        chosenSwatch.transform.SetParent(_codeRow, false);
        _cloakChosenImage = chosenSwatch.AddComponent<Image>();
        _cloakChosenImage.raycastTarget = false;

        _cloakNoteText = WaitingRoomPanel.CreateLabel(
            _cloakContent,
            "CloakNote",
            Lang.Pick("Pick a hat, then adjust the matching cloak colour as you like.\nTeammates see your outfit when the host allows cloaks and hats.",
                "戴帽时自动配色，之后可自由改色。摘帽保留当前颜色。\n房主开启「允许斗篷和帽子」后，队友就能看到你的装扮。"),
            new Vector2(0.03f, 1f),
            new Vector2(0.97f, 1f),
            Vector2.zero,
            Vector2.zero,
            13,
            Muted,
            TextAnchor.UpperLeft
        );

        Refresh();

        _componentGroup = parent;
        _activeSelf = false;
        parent.AddComponent(this);
        GameObject.transform.SetParent(UiManager.UiGameObject!.transform, false);
        Object.DontDestroyOnLoad(GameObject);
        GameObject.SetActive(false);
    }

    private RectTransform CreatePageArea(string name) {
        var area = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        StretchUnder(area, _pages, NoteHeight + SectionGap);
        return area;
    }

    private NativeMenuAction CreateCategory(RectTransform root, Page page, float top) {
        var action = NativeMenuAction.Create(root, page.ToString(), PageTitle(page), () => ShowPage(page), 30);
        var rect = (RectTransform) action.Root.transform;
        rect.anchorMin = new Vector2(.06f, 1f);
        rect.anchorMax = new Vector2(.94f, 1f);
        PlaceInRow(action.Root, top, 52f);
        return action;
    }

    private static string PageTitle(Page page) => page switch {
        Page.Own => Lang.Pick("Personal settings", "个人设置"),
        Page.Cloak => Lang.Pick("Outfit", "角色装扮"),
        Page.Room => Lang.Pick("Room settings", "房间设置"),
        _ => ""
    };

    private static void StretchUnder(RectTransform child, RectTransform parent, float top) {
        child.SetParent(parent, false);
        child.anchorMin = Vector2.zero;
        child.anchorMax = Vector2.one;
        child.offsetMin = Vector2.zero;
        child.offsetMax = new Vector2(0f, -top);
    }

    /// <summary>
    /// Makes the box that one group of choices is laid out in, across the panel at the given depth from its top.
    /// </summary>
    /// <param name="name">The name of the box.</param>
    /// <param name="top">How far below the top of the panel, or of the page it goes on, the box begins.</param>
    /// <param name="height">How tall the box is.</param>
    /// <param name="page">The page that it goes on.</param>
    /// <returns>The transform to put the choices under.</returns>
    private static Transform CreateSection(string name, float top, float height, Transform page) {
        var section = new GameObject(name);
        var sectionRect = section.AddComponent<RectTransform>();
        sectionRect.anchorMin = new Vector2(0f, 1f);
        sectionRect.anchorMax = new Vector2(1f, 1f);
        sectionRect.pivot = new Vector2(0.5f, 1f);
        sectionRect.anchoredPosition = new Vector2(0f, -top);
        sectionRect.sizeDelta = new Vector2(0f, height);
        section.transform.SetParent(page, false);

        return section.transform;
    }

    private void LayOutOwnPage() {
        var noteHeight = NoteHeightOf(_outlineNoteText);
        var note = _outlineNoteText.rectTransform;
        note.sizeDelta = new Vector2(note.sizeDelta.x, noteHeight);
        var mapHeight = OutlineNoteTop + noteHeight;
        _mapArea.sizeDelta = new Vector2(_mapArea.sizeDelta.x, mapHeight);

        var enemyTop = mapHeight + SectionGap;
        _enemyArea.anchoredPosition = new Vector2(_enemyArea.anchoredPosition.x, -enemyTop);

        var teammateTop = enemyTop + _enemyArea.sizeDelta.y + SectionGap;
        var teammateNoteHeight = NoteHeightOf(_teammateNoteText);
        var teammateNote = _teammateNoteText.rectTransform;
        teammateNote.sizeDelta = new Vector2(teammateNote.sizeDelta.x, teammateNoteHeight);
        _teammateArea.anchoredPosition = new Vector2(_teammateArea.anchoredPosition.x, -teammateTop);
        _teammateArea.sizeDelta = new Vector2(_teammateArea.sizeDelta.x, TeammateNoteTop + teammateNoteHeight);
        var pingTop = teammateTop + TeammateNoteTop + teammateNoteHeight + SectionGap;
        var pingArea = (RectTransform) _pingAction.Root.transform.parent;
        pingArea.anchoredPosition = new Vector2(0f, -pingTop);
        _ownContent.sizeDelta = new Vector2(0f, pingTop + NetworkHeight);
    }

    private const float NetworkHeight = 5 * RowHeight + 2 * SectionGap;

    private NativeMenuOption CreateToggleRow(Transform parent, string name, string label, float top, Action<bool> change) =>
        CreateOptionRow(parent, name, label, top, ToggleValues(), index => {
            change(index != 0);
            _modSettings.Save();
            Refresh();
        });

    private static string[] ToggleValues() => [Lang.Pick("Off", "关"), Lang.Pick("On", "开")];

    internal static NativeMenuOption CreateOptionRow(
        Transform parent, string name, string label, float top, string[] values, Action<int> change
    ) {
        WaitingRoomPanel.CreateLabel(parent, name + "Label", label, new Vector2(.03f, 1f), new Vector2(.67f, 1f),
            new Vector2(0f, RowHeight), new Vector2(0f, -top), 15, Color.white, TextAnchor.MiddleLeft);
        var option = NativeMenuOption.Create(parent, name, values, 0, change, 15);
        var rect = (RectTransform) option.Root.transform;
        rect.anchorMin = new Vector2(.67f, 1f);
        rect.anchorMax = new Vector2(.97f, 1f);
        PlaceInRow(option.Root, top, RowHeight);
        return option;
    }

    internal static NativeMenuAction CreateAction(
        Transform parent, string name, string text, Vector2 anchorMin, Vector2 anchorMax, Action click
    ) {
        var action = NativeMenuAction.Create(parent, name, text, click, 15);
        var rect = (RectTransform) action.Root.transform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return action;
    }

    /// <summary>
    /// Puts a button made across the given part of the width at the given depth below the top of what it is in, at the
    /// given height.
    /// </summary>
    internal static void PlaceInRow(GameObject button, float top, float height) {
        var rect = button.GetComponent<RectTransform>();
        rect.offsetMin = new Vector2(0f, -(top + height));
        rect.offsetMax = new Vector2(0f, -top);
    }

    /// <summary>
    /// Makes a page in a box that scrolls down where what is on it is taller than the box: with the mouse's wheel, by
    /// dragging the page or the bar at its right, which shows only then, and with a gamepad as it moves onto what is
    /// out of sight (see <see cref="Util.PadNavigation"/>). The bar has room of its own, so the page is as wide either
    /// way.
    /// </summary>
    /// <param name="box">The box.</param>
    /// <returns>What goes on the page, across it from its top, whose height is set as it is laid out.</returns>
    internal static RectTransform CreateScrollingPage(Transform box) {
        var scroll = new GameObject("Scroll");
        var scrollRect = scroll.AddComponent<RectTransform>();
        scrollRect.anchorMin = Vector2.zero;
        scrollRect.anchorMax = Vector2.one;
        scrollRect.offsetMin = Vector2.zero;
        scrollRect.offsetMax = Vector2.zero;
        scroll.transform.SetParent(box, false);

        // Something that the mouse points at all over the page, for the wheel and for dragging, and that draws nothing
        var pointedAt = scroll.AddComponent<Image>();
        pointedAt.color = Color.clear;

        var viewport = new GameObject("Viewport");
        var viewportRect = viewport.AddComponent<RectTransform>();
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = Vector2.zero;
        viewportRect.offsetMax = new Vector2(-(ScrollbarWidth + 2f), 0f);
        viewport.AddComponent<RectMask2D>();
        viewport.transform.SetParent(scroll.transform, false);

        var content = new GameObject("Content");
        var contentRect = content.AddComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.anchoredPosition = Vector2.zero;
        contentRect.sizeDelta = Vector2.zero;
        content.transform.SetParent(viewport.transform, false);

        var bar = new GameObject("Scrollbar");
        var barRect = bar.AddComponent<RectTransform>();
        barRect.anchorMin = new Vector2(1f, 0f);
        barRect.anchorMax = new Vector2(1f, 1f);
        barRect.pivot = new Vector2(1f, 0.5f);
        barRect.sizeDelta = new Vector2(ScrollbarWidth, 0f);
        barRect.anchoredPosition = Vector2.zero;
        bar.transform.SetParent(scroll.transform, false);
        var track = bar.AddComponent<Image>();
        track.color = new Color(1f, 1f, 1f, 0.08f);

        var slidingArea = new GameObject("Sliding Area");
        var areaRect = slidingArea.AddComponent<RectTransform>();
        areaRect.anchorMin = Vector2.zero;
        areaRect.anchorMax = Vector2.one;
        areaRect.offsetMin = Vector2.zero;
        areaRect.offsetMax = Vector2.zero;
        slidingArea.transform.SetParent(bar.transform, false);

        // Its anchors are set by the bar, by where the page is scrolled to and how much of it shows
        var handle = new GameObject("Handle");
        var handleRect = handle.AddComponent<RectTransform>();
        handleRect.offsetMin = Vector2.zero;
        handleRect.offsetMax = Vector2.zero;
        handle.transform.SetParent(slidingArea.transform, false);
        var handleImage = handle.AddComponent<Image>();
        var accent = Color.white;
        handleImage.color = new Color(accent.r, accent.g, accent.b, 0.5f);

        var scrollbar = bar.AddComponent<Scrollbar>();
        scrollbar.transition = Selectable.Transition.None;
        scrollbar.targetGraphic = handleImage;
        // A gamepad scrolls by moving onto what is out of sight, rather than stopping at the bar on its way
        scrollbar.navigation = new Navigation { mode = Navigation.Mode.None };
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scrollbar.handleRect = handleRect;

        var scrollView = scroll.AddComponent<ScrollRect>();
        scrollView.viewport = viewportRect;
        scrollView.content = contentRect;
        scrollView.horizontal = false;
        scrollView.vertical = true;
        scrollView.movementType = ScrollRect.MovementType.Clamped;
        scrollView.scrollSensitivity = 25f;
        scrollView.verticalScrollbar = scrollbar;
        scrollView.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        return contentRect;
    }

    /// <summary>
    /// Makes a row across a page that scrolls, as tall as given; where it sits is set as the page is laid out.
    /// </summary>
    private static RectTransform CreateRow(Transform page, string name, float height) {
        var row = new GameObject(name);
        var rect = row.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(0f, height);
        row.transform.SetParent(page, false);
        return rect;
    }

    private void LayOutCloakPage() {
        var area = (RectTransform) _cloakSection.transform;
        area.offsetMin = _personalMounted ? Vector2.zero : new Vector2(176f, -28f);
        area.offsetMax = _personalMounted ? new Vector2(0f, -NoteHeight - SectionGap) : new Vector2(200f, -16f);
        var gap = _personalMounted ? 10f : 16f;
        var top = 0f;
        PlaceRow(_hatRow, ref top, RowHeight, gap);
        PlaceRow(_cloakHeadRow, ref top, RowHeight, gap / 2f);
        PlaceRow(_cloakPresetRow, ref top, RowHeight, gap);
        PlaceRow(_hueRow, ref top, StripHeight, gap);
        PlaceRow(_lightRow, ref top, StripHeight, gap);
        PlaceRow(_codeRow, ref top, RowHeight, gap + 4f);
        PlaceRow(_cloakNoteText.rectTransform, ref top, NoteHeightOf(_cloakNoteText), 0f);
        _cloakContent.sizeDelta = new Vector2(0f, top + 4f);
    }

    /// <summary>
    /// Puts a row at a depth below the top of its page, as tall as given, and moves the depth under it with a gap.
    /// </summary>
    private static void PlaceRow(RectTransform row, ref float top, float height, float gap) {
        row.offsetMin = new Vector2(row.offsetMin.x, -(top + height));
        row.offsetMax = new Vector2(row.offsetMax.x, -top);
        top += height + gap;
    }

    /// <summary>
    /// How tall a note is with its text, at the width it has.
    /// </summary>
    private static float NoteHeightOf(Text note) => Mathf.Ceil(note.preferredHeight) + 2f;

    /// <summary>
    /// Makes a strip that a value from 0 at its left end to 1 at its right is chosen on, under a label at the left of
    /// its row: by a press of the mouse on it or a drag along it, or by holding the stick of a gamepad left or right
    /// while it is selected (see <see cref="ColourStrip"/>), as up and down move to the rows above and below.
    /// </summary>
    /// <param name="parent">What it is in.</param>
    /// <param name="name">Its name.</param>
    /// <param name="label">What its label says.</param>
    /// <param name="texture">Its picture, one row of colours, the first at its left end and the last at its right.</param>
    private static ColourStrip CreateStrip(Transform parent, string name, string label, Texture texture) {
        WaitingRoomPanel.CreateLabel(
            parent,
            name + "Label",
            label,
            new Vector2(0.03f, 1f),
            new Vector2(0.19f, 1f),
            new Vector2(0f, StripHeight),
            Vector2.zero,
            13,
            Muted,
            TextAnchor.MiddleLeft
        );

        var strip = new GameObject(name);
        var rect = strip.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.19f, 1f);
        rect.anchorMax = new Vector2(0.97f, 1f);
        rect.offsetMin = new Vector2(0f, -StripHeight);
        rect.offsetMax = Vector2.zero;
        strip.transform.SetParent(parent, false);

        // From the middle of the first colour to the middle of the last, so that each end shows its own
        var image = strip.AddComponent<RawImage>();
        image.texture = texture;
        var half = 0.5f / texture.width;
        image.uvRect = new Rect(half, 0f, 1f - 2f * half, 1f);

        // The marker that says where on the strip the value is: a light line in a dark one, which shows on any colour
        var area = new GameObject("Area");
        var areaRect = area.AddComponent<RectTransform>();
        areaRect.anchorMin = Vector2.zero;
        areaRect.anchorMax = Vector2.one;
        areaRect.offsetMin = Vector2.zero;
        areaRect.offsetMax = Vector2.zero;
        area.transform.SetParent(strip.transform, false);

        var marker = new GameObject("Marker");
        var markerRect = marker.AddComponent<RectTransform>();
        markerRect.anchorMin = new Vector2(0f, 0f);
        markerRect.anchorMax = new Vector2(0f, 1f);
        markerRect.sizeDelta = new Vector2(6f, 6f);
        marker.transform.SetParent(area.transform, false);
        var markerImage = marker.AddComponent<Image>();
        markerImage.color = new Color(0f, 0f, 0f, 0.85f);
        markerImage.raycastTarget = false;

        var line = new GameObject("Line");
        var lineRect = line.AddComponent<RectTransform>();
        lineRect.anchorMin = Vector2.zero;
        lineRect.anchorMax = Vector2.one;
        lineRect.offsetMin = new Vector2(2f, 2f);
        lineRect.offsetMax = new Vector2(-2f, -2f);
        line.transform.SetParent(marker.transform, false);
        var lineImage = line.AddComponent<Image>();
        lineImage.color = Color.white;
        lineImage.raycastTarget = false;

        var slider = strip.AddComponent<ColourStrip>();
        slider.transition = Selectable.Transition.None;
        slider.targetGraphic = image;
        slider.navigation = new Navigation { mode = Navigation.Mode.Vertical };
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = 0f;
        slider.maxValue = 1f;
        slider.wholeNumbers = false;
        slider.handleRect = markerRect;
        return slider;
    }

    /// <summary>
    /// Makes the box that takes the code of a colour, such as #7A3CFF, in the row at the given depth.
    /// </summary>
    private static InputField CreateCodeField(Transform parent, float top) {
        var box = new GameObject("CloakCode");
        var rect = box.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.19f, 1f);
        rect.anchorMax = new Vector2(0.49f, 1f);
        rect.offsetMin = new Vector2(0f, -(top + 28f));
        rect.offsetMax = new Vector2(0f, -top);
        box.transform.SetParent(parent, false);

        var background = box.AddComponent<Image>();
        background.sprite = Resources.TextureManager.InputFieldBg.Neutral;
        background.type = Image.Type.Sliced;

        var placeholder = CreateBoxText(box.transform, "Placeholder", new Color(1f, 1f, 1f, 0.5f));
        placeholder.text = "#RRGGBB";
        var text = CreateBoxText(box.transform, "Text", Color.white);

        var field = box.AddComponent<InputField>();
        field.targetGraphic = background;
        field.placeholder = placeholder;
        field.textComponent = text;
        field.characterLimit = 7;
        field.lineType = InputField.LineType.SingleLine;

        // Only what a code is made of, in capitals: a # at the start and the digits of base sixteen
        field.onValidateInput += (_, index, added) => added == '#'
            ? index == 0 ? '#' : '\0'
            : Uri.IsHexDigit(added)
                ? char.ToUpperInvariant(added)
                : '\0';

        // As the mod's other boxes: a gamepad that moves onto it doesn't start typing, and the caret can be found
        field.shouldActivateOnSelect = false;
        field.caretWidth = 2;
        return field;
    }

    /// <summary>
    /// Makes a line of text across a box, a little in from its sides, drawn even where it is taller than the box.
    /// </summary>
    private static Text CreateBoxText(Transform box, string name, Color colour) {
        var textObject = new GameObject(name);
        var rect = textObject.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(5f, 0f);
        rect.offsetMax = new Vector2(-5f, 0f);
        textObject.transform.SetParent(box, false);

        var text = textObject.AddComponent<Text>();
        text.font = Resources.FontManager.UIFontRegular;
        text.fontSize = 15;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = colour;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.supportRichText = false;
        return text;
    }

    /// <summary>
    /// The picture of the strip of hues: every hue at its fullest, red at both ends.
    /// </summary>
    private static Texture2D HueTexture() {
        var texture = new Texture2D(HueTexels, 1, TextureFormat.RGBA32, false) {
            name = "SSMP cloak hues",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color32[HueTexels];
        for (var i = 0; i < HueTexels; i++) {
            pixels[i] = FromHsl((float) i / (HueTexels - 1), 1f, 0.5f);
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    /// <summary>
    /// Gives the page what the choices of the room are read from and sent through. What the server sends is drawn as
    /// it comes, while the page is open.
    /// </summary>
    /// <param name="link">The link.</param>
    public void SetRoomSettings(RoomSettingsLink link) => _roomView.SetRoomSettings(link);

    internal void ShowPersonalSettings(RectTransform host) {
        if (_personalMounted) return;
        _lobbyPage = _page;
        _personalMounted = true;
        _linkedPreset = null;
        StretchUnder(_pages, host, 0f);
        ShowPage(Page.Own);
    }

    internal void HidePersonalSettings() {
        if (!_personalMounted) return;
        if (_cloakCodeField.isFocused) _cloakCodeField.DeactivateInputField();
        StretchUnder(_pages, GameObject.GetComponent<RectTransform>(), 0f);
        _personalMounted = false;
        _linkedPreset = null;
        _endEditFrame = -1;
        _page = _lobbyPage;
        if (GameObject.activeInHierarchy) Refresh();
        ShowPreviewWithPage();
    }

    internal bool TryGoBack() {
        if (_personalMounted || _page == Page.Categories) return false;

        var page = _page;
        ShowPage(Page.Categories);
        _categories[(int) page - 1].Selectable.Select();
        return true;
    }

    /// <summary>
    /// Shows a part of the page.
    /// </summary>
    /// <param name="page">The part.</param>
    private void ShowPage(Page page) {
        var eventSystem = EventSystem.current;
        var selection = eventSystem?.currentSelectedGameObject;
        if (selection != null && selection.transform.IsChildOf(_pages)) {
            eventSystem?.SetSelectedGameObject(null);
        }
        var wasRoom = ShowingRoom;
        _page = page;
        if (wasRoom != ShowingRoom) _updateMenuChrome();
        Refresh();
        ShowPreviewWithPage();

        if (_personalMounted || page == Page.Categories) return;
        if (page == Page.Room) {
            _roomView.Focus();
            return;
        }
        var active = page == Page.Own ? _ownContent.gameObject : _cloakSection;
        foreach (var control in active.GetComponentsInChildren<Selectable>()) {
            if (!control.IsInteractable() || control.navigation.mode == Navigation.Mode.None) continue;
            control.Select();
            break;
        }
    }

    /// <summary>
    /// Has the cloak drawn in the given colour, or in its own for null.
    /// </summary>
    private void ChooseCloak(Color? colour) {
        CloakColours.Choose(colour);
        Refresh();
    }

    /// <summary>
    /// Gives the cloak the hue at a place on the strip of hues, as light as it is. A grey has no hue to change, so it
    /// takes the hue at its fullest.
    /// </summary>
    /// <param name="hue">The hue, from 0 to 1.</param>
    private void ChooseHue(float hue) {
        _hue = hue;
        if (_saturation < 0.05f) {
            _saturation = 1f;
        }

        ChooseFromStrips();
    }

    /// <summary>
    /// Makes the cloak as light as a place on the strip of how light it is, from black to white, in its hue.
    /// </summary>
    /// <param name="lightness">How light, from 0 to 1.</param>
    private void ChooseLightness(float lightness) {
        _lightness = lightness;
        ChooseFromStrips();
    }

    /// <summary>
    /// Has the cloak drawn in the colour that the strips show.
    /// </summary>
    private void ChooseFromStrips() {
        var colour = FromHsl(_hue, _saturation, _lightness);
        _stripColour = colour;
        CloakColours.Choose(colour, moving: true);
        RefreshCloak();
    }

    /// <summary>
    /// Has the cloak drawn in a colour typed as a code, unless it already is.
    /// </summary>
    private void ChooseCode(Color colour) {
        if (CloakColours.Chosen is { } chosen && SameColour(chosen, colour)) {
            return;
        }

        CloakColours.Choose(colour);
        RefreshCloak();
    }

    /// <summary>
    /// The colour of a code, such as #7A3CFF or 7A3CFF; with short ones too, such as #73F for #7733FF, once the code
    /// is all typed.
    /// </summary>
    /// <param name="text">The code.</param>
    /// <param name="shortToo">Whether a code of three digits is taken too.</param>
    /// <returns>The colour, or null for a code of none.</returns>
    private static Color? ReadCode(string text, bool shortToo) {
        var digits = text.Trim().TrimStart('#');
        if (shortToo && digits.Length == 3) {
            digits = $"{digits[0]}{digits[0]}{digits[1]}{digits[1]}{digits[2]}{digits[2]}";
        }

        if (digits.Length != 6 ||
            !uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)) {
            return null;
        }

        return (Color) CloakColours.ToColor((int) value);
    }

    /// <summary>
    /// Whether two colours have the same RGB bytes.
    /// </summary>
    private static bool SameColour(Color one, Color other) {
        Color32 a = one;
        Color32 b = other;
        return a.r == b.r && a.g == b.g && a.b == b.b;
    }

    /// <summary>
    /// Moves the strips to a colour, unless they show it: to its hue, saturation and lightness, keeping the hue they
    /// had for a colour that has none.
    /// </summary>
    private void FollowColour(Color colour) {
        if (_stripColour is { } shown && SameColour(shown, colour)) {
            return;
        }

        _stripColour = colour;
        var max = Mathf.Max(colour.r, Mathf.Max(colour.g, colour.b));
        var min = Mathf.Min(colour.r, Mathf.Min(colour.g, colour.b));
        var chroma = max - min;
        _lightness = (max + min) / 2f;
        if (chroma <= 0f) {
            _saturation = 0f;
            return;
        }

        _saturation = Mathf.Clamp01(chroma / (1f - Mathf.Abs(2f * _lightness - 1f)));
        var sector = max == colour.r
            ? Mathf.Repeat((colour.g - colour.b) / chroma, 6f)
            : max == colour.g
                ? (colour.b - colour.r) / chroma + 2f
                : (colour.r - colour.g) / chroma + 4f;
        _hue = sector / 6f;
    }

    /// <summary>
    /// The colour of a hue, saturation and lightness, each from 0 to 1: black at no lightness, white at the most, and
    /// the hue at its fullest halfway.
    /// </summary>
    private static Color FromHsl(float hue, float saturation, float lightness) {
        var chroma = (1f - Mathf.Abs(2f * lightness - 1f)) * saturation;
        var sector = Mathf.Repeat(hue, 1f) * 6f;
        var second = chroma * (1f - Mathf.Abs(sector % 2f - 1f));
        var (r, g, b) = sector switch {
            < 1f => (chroma, second, 0f),
            < 2f => (second, chroma, 0f),
            < 3f => (0f, chroma, second),
            < 4f => (0f, second, chroma),
            < 5f => (second, 0f, chroma),
            _ => (chroma, 0f, second)
        };
        var light = lightness - chroma / 2f;
        return new Color(r + light, g + light, b + light, 1f);
    }

    private void LinkCloakControls(int pressed) {
        if (_linkedPreset == pressed) {
            return;
        }

        _linkedPreset = pressed;
        var tab = _personalMounted ? _cloakTabAction.Selectable : null;
        Selectable Preset(int index) => index == 0 ? _cloakOwnAction.Selectable : _cloakSwatches[index - 1].Button;

        _hatOption.Selectable.navigation = new Navigation {
            mode = Navigation.Mode.Explicit,
            selectOnUp = tab,
            selectOnDown = Preset(pressed)
        };
        for (var i = 0; i <= _cloakSwatches.Count; i++) {
            Preset(i).navigation = new Navigation {
                mode = Navigation.Mode.Explicit,
                selectOnLeft = i > 0 ? Preset(i - 1) : null,
                selectOnRight = i < _cloakSwatches.Count ? Preset(i + 1) : null,
                selectOnUp = _hatOption.Selectable,
                selectOnDown = _hueStrip
            };
        }

        _hueStrip.navigation = new Navigation {
            mode = Navigation.Mode.Explicit,
            selectOnUp = Preset(pressed),
            selectOnDown = _lightStrip
        };
        _lightStrip.navigation = new Navigation {
            mode = Navigation.Mode.Explicit,
            selectOnUp = _hueStrip,
            selectOnDown = _cloakCodeField
        };
        _cloakCodeField.navigation = new Navigation {
            mode = Navigation.Mode.Explicit,
            selectOnUp = _lightStrip
        };
    }

    /// <summary>
    /// Draws the strip of how light the cloak is in its hue and saturation, from black to white, unless it is drawn so.
    /// </summary>
    private void DrawLightStrip() {
        if (_lightDrawnFor is { } drawn && Mathf.Approximately(drawn.Hue, _hue) &&
            Mathf.Approximately(drawn.Saturation, _saturation)) {
            return;
        }

        _lightDrawnFor = (_hue, _saturation);
        for (var i = 0; i < LightTexels; i++) {
            _lightPixels[i] = FromHsl(_hue, _saturation, (float) i / (LightTexels - 1));
        }

        _lightTexture.SetPixels32(_lightPixels);
        _lightTexture.Apply(false);
    }

    internal void RefreshCloakStatus() {
        if (_page == Page.Cloak && _cloakSection.activeInHierarchy) {
            SetCloakStatus(Array.FindIndex(CloakPalette.Presets,
                preset => preset.Palette.Main == CloakColours.SelectedRgb));
        }
    }

    private void RefreshCloak() {
        if (_page != Page.Cloak) {
            return;
        }

        _hatOption.SetIndex((int) CloakColours.Hat);
        var chosen = CloakColours.Chosen;
        _cloakOwnAction.SetColor(chosen == null ? Color.white : Muted);

        var named = -1;
        for (var i = 0; i < _cloakSwatches.Count; i++) {
            var rgb = CloakPalette.Presets[i].Palette.Main;
            var picked = CloakColours.SelectedRgb == rgb;
            if (picked) {
                named = i;
            }

            Color full = CloakColours.ToColor(rgb);
            _cloakSwatches[i].Image.color = picked ? full : new Color(full.r, full.g, full.b, 0.7f);
        }

        FollowColour(CloakColours.Kept);
        LinkCloakControls(named >= 0 ? named + 1 : 0);

        _hueStrip.SetValueWithoutNotify(_hue);
        _lightStrip.SetValueWithoutNotify(_lightness);
        DrawLightStrip();

        if (!_cloakCodeField.isFocused) {
            _cloakCodeField.SetTextWithoutNotify(chosen is { } code ? "#" + ColorUtility.ToHtmlStringRGB(code) : "");
        }

        _cloakChosenImage.color = CloakColours.Display;
        SetCloakStatus(named);
    }

    private void SetCloakStatus(int named) {
        var hat = CloakColours.Hat;
        _cloakStatusText.text = CloakColours.SelectedRgb switch {
            null => Lang.Pick("Original red", "原版红"),
            int rgb when hat != CourierHat.None && rgb == hat.MainRgb() => Lang.Pick("Hat colour", "帽子配色"),
            _ when named >= 0 => Lang.Pick(CloakPalette.Presets[named].English, CloakPalette.Presets[named].Chinese),
            _ => Lang.Pick("Custom", "自定义")
        };
        if (CloakColours.MatchesTeammate()) {
            _cloakStatusText.text += Lang.Pick(" · In use", " · 队友同色");
        }
    }

    /// <summary>
    /// Draws the choices as they currently stand.
    /// </summary>
    private void Refresh() {
        _categoryMenu.SetActive(!_personalMounted && _page == Page.Categories);
        _ownTabAction.Root.SetActive(_personalMounted);
        _cloakTabAction.Root.SetActive(_personalMounted);
        _ownTabAction.SetColor(_page == Page.Own ? Color.white : Muted);
        _cloakTabAction.SetColor(_page == Page.Cloak ? Color.white : Muted);
        _pageTitle.gameObject.SetActive(!_personalMounted && _page is Page.Own or Page.Cloak);
        _pageTitle.text = PageTitle(_page);
        var outfit = _page == Page.Cloak && !_personalMounted;
        _pageTitle.fontSize = outfit ? 30 : 24;
        PlaceInRow(_pageTitle.gameObject, outfit ? -56f : 0f, outfit ? 38f : NoteHeight);
        foreach (var section in _ownSections) {
            section.SetActive(_page == Page.Own);
        }

        _cloakSection.SetActive(_page == Page.Cloak);
        _roomView.Root.gameObject.SetActive(ShowingRoom);
        if (ShowingRoom) _roomView.Refresh();
        if (_page == Page.Cloak) {
            RefreshCloak();
            LayOutCloakPage();
        }

        _mapOutlineAction.SetIndex(_modSettings.OutlineOwnMapIcon ? 1 : 0);

        var selectedEffect = TeammateEffects.IndexOf(_modSettings.TeammateEffects);
        var percent = Mathf.RoundToInt(TeammateEffects.Choices[selectedEffect].Strength * 100f);
        _teammateNoteText.text = Lang.Pick(
            $"Teammates' tool bursts and Silk Skill effects display at {percent}% opacity.",
            $"队友的道具爆炸、火花和灵丝技能特效以 {percent}% 不透明度显示。"
        );
        LayOutOwnPage();

        _healthBarsAction.SetIndex(_modSettings.ShowEnemyHealthBars ? 1 : 0);
        _checkUpdates.SetIndex(_modSettings.CheckModUpdates ? 1 : 0);
        _updatePrompt.SetIndex(_modSettings.ShowUpdatePrompt ? 1 : 0);
        _installedChanges.SetIndex(_modSettings.ShowInstalledChanges ? 1 : 0);
        _dpsAction.SetIndex(_modSettings.ShowEncounterDps ? 1 : 0);
        _vitalsAction.SetIndex((int) _modSettings.TeammateVitals is >= 0 and <= 3
            ? (int) _modSettings.TeammateVitals : (int) VitalsMode.Combat);
        _pingAction.SetIndex(_modSettings.DisplayPing ? 1 : 0);
        _teammateEffectAction.SetIndex(selectedEffect);
    }

    /// <summary>Shows the panel, with the choices of the room as they stand now.</summary>
    public void Show() {
        if (!_activeSelf && !_personalMounted) {
            _page = Page.Categories;
        }
        _activeSelf = true;
        GameObject.SetActive(_componentGroup.IsActive());
        Refresh();
        ShowPreviewWithPage();
    }

    /// <summary>Hides the panel.</summary>
    public void Hide() {
        _activeSelf = false;
        GameObject.SetActive(false);
        ShowPreviewWithPage();
    }

    /// <inheritdoc />
    public void SetGroupActive(bool groupActive) {
        if (GameObject == null) return;
        var shown = _activeSelf && groupActive;
        GameObject.SetActive(shown);

        // Drawn again now that it is in the canvas, where its notes are measured at the scale they are drawn at
        if (shown) {
            Refresh();
        }

        ShowPreviewWithPage();
    }

    /// <inheritdoc />
    public void SetActive(bool active) {
        _activeSelf = active;
        GameObject.SetActive(_activeSelf && _componentGroup.IsActive());
        ShowPreviewWithPage();
    }

    /// <summary>
    /// Has this player's Hornet sit on the menu while the page is shown, and let her go while it is not. She sits on
    /// the menu rather than in the page, which ends above its bottom edge.
    /// </summary>
    private void ShowPreviewWithPage() {
        if (_preview == null || _outfitPreview == null) return;
        var visible = !_personalMounted && GameObject.activeSelf;
        _preview.gameObject.SetActive(visible && _page == Page.Own);
        _outfitPreview.gameObject.SetActive(visible && _page == Page.Cloak);
    }

    /// <inheritdoc />
    public Vector2 GetPosition() {
        var position = GameObject.GetComponent<RectTransform>().anchorMin;
        return new Vector2(position.x * 1920f, position.y * 1080f);
    }

    /// <inheritdoc />
    public void SetPosition(Vector2 position) {
        var rectTransform = GameObject.GetComponent<RectTransform>();
        rectTransform.anchorMin = rectTransform.anchorMax = new Vector2(position.x / 1920f, position.y / 1080f);
    }

    /// <inheritdoc />
    public Vector2 GetSize() => GameObject.GetComponent<RectTransform>().sizeDelta;

    /// <summary>
    /// The parts of the page.
    /// </summary>
    private enum Page {
        Categories,

        /// <summary>The choices that change only how this player's own game draws things.</summary>
        Own,

        Cloak,

        /// <summary>The choices of the room, which the host makes for everyone.</summary>
        Room
    }
}
