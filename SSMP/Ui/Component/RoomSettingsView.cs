using System;
using System.Collections.Generic;
using SSMP.Api.Server;
using SSMP.Game.Client;
using SSMP.Game.Settings;
using SSMP.Ui.Util;
using SSMP.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static SSMP.Util.Lang;

namespace SSMP.Ui.Component;

internal sealed class RoomSettingsView {
    private const float RowHeight = 63f;
    private const float CheckpointHeight = 32f;
    private const float BodyTop = 336f;
    private static readonly string[] DropMultiplierValues = ["×1", "×1.5", "×2"];
    private readonly ModSettings _settings;
    private readonly bool _inPause;
    internal RectTransform Root { get; }
    private readonly NativeMenuAction _back;
    private readonly Text _title, _hint;
    private readonly Animator? _fleur;
    private readonly Animator? _cursor;
    private readonly RectTransform _highlight;
    private static Sprite? _gradient;
    private readonly Page[] _pages;
    private readonly RectTransform _mark, _belowCheckpoint;
    private readonly Text _status, _checkpoint;
    private float _nextCheckpointRefresh;
    private int _current;
    private RoomSettingsLink? _room;

    private sealed class Page(string english, string chinese, RectTransform root, NativeMenuAction tab) {
        public string Name => Pick(english, chinese);
        public RectTransform Root { get; } = root;
        public NativeMenuAction Tab { get; } = tab;
        public readonly List<(Selectable Control, RectTransform Row)> Controls = [];
        public readonly List<Action<IServerSettings, bool>> RefreshRows = [];
    }

    private ServerSettings Own => _settings.ServerSettings ??= new ServerSettings();
    private IServerSettings Shown => CanEdit || _room == null ? Own : _room.Joined;
    private bool CanEdit => _room != null && (_room.IsHosting() || (!_inPause && !_room.IsConnected()));

    public RoomSettingsView(RectTransform parent, ModSettings settings, Action back, bool inPause = false) {
        _settings = settings;
        _inPause = inPause;
        Root = Stretch(parent, "Room settings");
        Root.anchorMin = Root.anchorMax = new Vector2(.5f, .5f);
        Root.sizeDelta = new Vector2(960f, 1080f);
        Root.gameObject.SetActive(false);
        Fade(Root, "Backdrop", 540f, 2100f, 1080f, new Color(.012f, .028f, .06f, .94f));
        _title = NativeMenuAction.CreateLabel(Root, "Title", "", 54);
        _title.rectTransform.anchorMin = new Vector2(0f, 1f);
        SettingsPanel.PlaceInRow(_title.gameObject, 109f, 76f);
        _fleur = ConnectInterfaceHelpers.AddNativeFleur(_title.rectTransform, 35f);
        _pages = [
            CreatePage("Room rules", "房间规则", 0),
            CreatePage("Co-op actions", "合作动作", 1),
            CreatePage("Enemies & loot", "怪物与掉落", 2)
        ];
        Divider(Root, 271f);
        _mark = CenteredMenuStyle.AddDiamond(Root, "Active tab", Vector2.zero, 13f, CenteredMenuStyle.Ivory);
        _status = Label(Root, "Authority", 282f, 44f, 25, TextAnchor.MiddleCenter);
        _status.color = CenteredMenuStyle.Muted;
        Divider(Root, 840f);
        CenteredMenuStyle.AddDiamond(Root, "Silk", new Vector2(0, -300f), 10f, CenteredMenuStyle.Ivory);
        _hint = Label(Root, "Description", 853f, 99f, 28, TextAnchor.MiddleCenter);
        _hint.color = new Color(.87f, .9f, .94f);
        _back = NativeMenuAction.Create(Root, "Back", "", back, 35);
        var footer = (RectTransform) _back.Root.transform;
        footer.anchorMin = new Vector2(.38f, 1f);
        footer.anchorMax = new Vector2(.62f, 1f);
        SettingsPanel.PlaceInRow(footer.gameObject, 969f, 76f);
        foreach (var x in new[] { -218f, 218f }) {
            var line = Fade(Root, "Footer", 1007f, 260f, 2f, CenteredMenuStyle.Muted);
            line.anchoredPosition += new Vector2(x, 0f);
        }
        OnSelect(_back.Selectable, () => ShowHint(Pick("Return to settings.", "返回上一级设置。")));
        _highlight = Fade(Root, "Focus", 0f, 0f, RowHeight, new Color(.85f, .92f, 1f, .16f));
        var cursor = Stretch(_highlight, "Cursor");
        cursor.anchorMin = cursor.anchorMax = new Vector2(0f, .5f);
        cursor.anchoredPosition = new Vector2(12f, 0f);
        cursor.localScale = Vector3.one * .68f;
        DialoguePanel.AddMenuCursors(cursor);
        if (cursor.childCount == 2) {
            cursor.GetChild(1).gameObject.SetActive(false);
            _cursor = cursor.GetChild(0).GetComponent<Animator>();
        } else {
            CenteredMenuStyle.AddDiamond(cursor, "Focus mark", Vector2.zero, 14f, Color.white);
        }

        var rules = _pages[0];
        AddSwitch(rules, rules.Root, 0f, nameof(IServerSettings.AskBeforeSteelSoulDeath),
            "Ask before permanent Steel Soul death", "钢魂结算前询问回档");
        _checkpoint = Label(rules.Root, "SteelCheckpoint", RowHeight, CheckpointHeight, 22);
        _checkpoint.color = CenteredMenuStyle.Muted;
        _belowCheckpoint = Stretch(rules.Root, "RulesBelowCheckpoint");
        AddSwitch(rules, _belowCheckpoint, RowHeight, nameof(IServerSettings.LocalClashHitstop),
            "Clash hitstop only for the striker", "拼刀顿帧只停自己");
        AddSwitch(rules, _belowCheckpoint, 2 * RowHeight, nameof(IServerSettings.IncreaseRescueHits),
            "Increase hits after each rescue", "破茧所需次数递增");
        Divider(_belowCheckpoint, 3 * RowHeight + 9f);
        const float displayTop = 3 * RowHeight + 18f;
        AddSwitch(rules, _belowCheckpoint, displayTop, nameof(IServerSettings.DisplayNames), "Player names", "显示玩家名称");
        AddSwitch(rules, _belowCheckpoint, displayTop + RowHeight, nameof(IServerSettings.AllowSkins),
            "Cloaks and hats", "允许斗篷和帽子");
        AddSwitch(rules, _belowCheckpoint, displayTop + 2 * RowHeight, nameof(IServerSettings.AlwaysShowMapIcons),
            "Share all map locations", "全员共享地图位置");
        AddSwitch(rules, _belowCheckpoint, displayTop + 3 * RowHeight, nameof(IServerSettings.OnlyBroadcastMapIconWithCompass),
            "Share when wearing a compass", "装备罗盘时共享位置");

        AddCoopActions(_pages[1]);
        AddEnemies(_pages[2]);
        Refresh();
    }

    private Page CreatePage(string english, string chinese, int index) {
        var root = Stretch(Root, english);
        root.offsetMax = new Vector2(0f, -BodyTop);
        var tab = NativeMenuAction.Create(Root, english + " tab", "", () => SelectPage(index), 36);
        var rect = (RectTransform) tab.Root.transform;
        rect.anchorMin = new Vector2(index / 3f, 1f);
        rect.anchorMax = new Vector2((index + 1) / 3f, 1f);
        SettingsPanel.PlaceInRow(tab.Root, 187f, 78f);
        OnSelect(tab.Selectable, ShowPageHint);
        var trigger = tab.Selectable.GetComponent<EventTrigger>();
        var move = new EventTrigger.Entry { eventID = EventTriggerType.Move };
        move.callback.AddListener(data => {
            if (data is AxisEventData { moveDir: MoveDirection.Left or MoveDirection.Right } axis) {
                var step = axis.moveDir == MoveDirection.Right ? 1 : -1;
                SelectPage((index + step + _pages.Length) % _pages.Length);
            }
        });
        trigger.triggers.Add(move);
        return new Page(english, chinese, root, tab);
    }

    private void SelectPage(int index) {
        _current = index;
        Refresh();
        _pages[index].Tab.Selectable.Select();
    }

    internal void Focus() {
        if (_fleur != null && _fleur.isActiveAndEnabled) _fleur.SetTrigger("show");
        _pages[_current].Tab.Selectable.Select();
    }

    public void SetRoomSettings(RoomSettingsLink? room) {
        if (_room != null) _room.Joined.ChangeEvent -= OnChanged;
        _room = room;
        if (_room != null) _room.Joined.ChangeEvent += OnChanged;
        Refresh();
    }

    private void OnChanged(string _) => ThreadUtil.RunActionOnMainThread(() => {
        if (Root != null && Root.gameObject.activeInHierarchy) Refresh();
    });

    public void Refresh() {
        var editable = CanEdit;
        var shown = Shown;
        var page = _pages[_current];
        _title.text = Pick("Room settings", "房间设置");
        _back.SetText(Pick("Back", "返回"));
        _status.text = _room?.IsHosting() == true ? Pick("Changes apply to everyone", "房主更改对全员生效")
            : editable ? Pick("Used when you host", "下次开房时生效") : Pick("Set by the host · View only", "房主设置 · 只读");
        for (var i = 0; i < _pages.Length; i++) {
            var item = _pages[i];
            item.Root.gameObject.SetActive(i == _current);
            item.Tab.SetText(item.Name);
            item.Tab.SetColor(i == _current ? Color.white : new Color(.69f, .72f, .78f));
        }
        _mark.anchorMin = _mark.anchorMax = new Vector2((_current + .5f) / _pages.Length, 1f);
        _mark.anchoredPosition = new Vector2(0f, -271f);
        foreach (var refresh in page.RefreshRows) refresh(shown, editable);
        if (page == _pages[0]) RefreshCheckpoint();
        LinkControls(page);
    }

    private void LinkControls(Page page) {
        var tab = page.Tab.Selectable;
        var controls = page.Controls.FindAll(item => item.Control.isActiveAndEnabled && item.Control.interactable);
        var back = _back.Selectable;
        var first = controls.Count == 0 ? back : controls[0].Control;
        var last = controls.Count == 0 ? tab : controls[^1].Control;
        foreach (var item in _pages) Link(item.Tab.Selectable, back, first);
        for (var i = 0; i < controls.Count; i++) {
            Link(controls[i].Control, i == 0 ? tab : controls[i - 1].Control,
                i + 1 == controls.Count ? back : controls[i + 1].Control);
        }
        Link(back, last, tab);
        var selected = EventSystem.current?.currentSelectedGameObject;
        var row = controls.Find(item => item.Control.gameObject == selected).Row;
        if (row != null) ShowRowHint(row);
        else ShowPageHint();
    }

    private static void Link(Selectable control, Selectable up, Selectable down) =>
        control.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnDown = down };

    internal void TickCheckpoint() {
        if (_pages[0].Root.gameObject.activeInHierarchy && Time.unscaledTime >= _nextCheckpointRefresh) RefreshCheckpoint();
    }

    private void RefreshCheckpoint() {
        _nextCheckpointRefresh = Time.unscaledTime + 1f;
        var location = _room?.SteelCheckpoint?.Invoke();
        var hasCheckpoint = !string.IsNullOrEmpty(location);
        _checkpoint.gameObject.SetActive(hasCheckpoint);
        if (hasCheckpoint) _checkpoint.text = Pick($"Co-op save · {location}", $"联机存档 · {location}");
        _belowCheckpoint.anchoredPosition = new Vector2(0f, hasCheckpoint ? -CheckpointHeight : 0f);
    }

    private static RectTransform Stretch(Transform parent, string name, float left = 0f, float right = 1f) {
        var rect = (RectTransform) new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(left, 0f);
        rect.anchorMax = new Vector2(right, 1f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static RectTransform Fade(RectTransform parent, string name, float centerY, float width, float height, Color color) {
        if (_gradient == null) {
            var texture = UiUtils.CreateHorizontalGradientTexture(128, 2);
            texture.wrapMode = TextureWrapMode.Clamp;
            _gradient = Sprite.Create(texture, new Rect(0, 0, 128, 2), new Vector2(.5f, .5f));
        }
        var image = CenteredMenuStyle.AddImage(parent, name, Vector2.zero, new Vector2(width, height), color);
        image.sprite = _gradient;
        var rect = image.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -centerY);
        return rect;
    }

    private static void Divider(RectTransform parent, float top) =>
        Fade(parent, "Divider", top, 1000f, 2f, new Color(.9f, .85f, .75f, .75f));

    private static Text Label(Transform parent, string name, float top, float height, int size,
        TextAnchor alignment = TextAnchor.MiddleLeft, float right = .96f) {
        var label = WaitingRoomPanel.CreateLabel(parent, name, "", new Vector2(.04f, 1f), new Vector2(right, 1f),
            new Vector2(0f, height), new Vector2(0f, -top), size, Color.white, alignment);
        label.resizeTextForBestFit = true;
        label.resizeTextMinSize = 20;
        label.resizeTextMaxSize = size;
        return label;
    }

    private void Change(Action<ServerSettings> update) {
        if (!CanEdit) return;
        update(Own);
        _settings.Save();
        if (_room!.IsHosting()) _room.SendToAll();
        Refresh();
    }

    private static (Func<IServerSettings, T> Read, Action<ServerSettings, T> Write) Bind<T>(string property) =>
        ((Func<IServerSettings, T>) typeof(IServerSettings).GetProperty(property)!.GetMethod!
            .CreateDelegate(typeof(Func<IServerSettings, T>)),
         (Action<ServerSettings, T>) typeof(ServerSettings).GetProperty(property)!.SetMethod!
            .CreateDelegate(typeof(Action<ServerSettings, T>)));

    private static void OnSelect(Selectable control, Action action) {
        var trigger = control.GetComponent<EventTrigger>() ?? control.gameObject.AddComponent<EventTrigger>();
        var select = new EventTrigger.Entry { eventID = EventTriggerType.Select };
        select.callback.AddListener(_ => action());
        trigger.triggers.Add(select);
    }

    private (Text Title, NativeMenuOption Option) AddRow(Page page, RectTransform parent, float top,
        string key, string[] values, Action<int> change, bool compact = false) {
        var row = Stretch(parent, key);
        row.anchorMin = new Vector2(0f, 1f);
        SettingsPanel.PlaceInRow(row.gameObject, top, RowHeight);
        var left = compact ? .64f : .71f;
        var size = compact ? 31 : 32;
        var title = Label(row, key + "Label", 0, RowHeight, size, right: left);
        title.rectTransform.anchorMin = new Vector2(compact ? .1f : .06f, 1f);
        var option = NativeMenuOption.Create(row, key, values, 0, change, size);
        var rect = (RectTransform) option.Root.transform;
        rect.anchorMin = new Vector2(left, 1f);
        rect.anchorMax = new Vector2(compact ? .99f : .95f, 1f);
        SettingsPanel.PlaceInRow(option.Root, 1f, RowHeight - 2f);
        var reader = title.gameObject.AddComponent<Selectable>();
        reader.transition = Selectable.Transition.None;
        page.Controls.Add((option.Selectable, row));
        page.Controls.Add((reader, row));
        page.RefreshRows.Add((_, editable) => reader.enabled = !editable);
        OnSelect(reader, () => ShowRowHint(row));
        OnSelect(option.Selectable, () => ShowRowHint(row));

        var trigger = row.gameObject.AddComponent<EventTrigger>();
        var hover = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        hover.callback.AddListener(_ => (reader.enabled ? reader : option.Selectable).Select());
        trigger.triggers.Add(hover);
        var click = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
        click.callback.AddListener(data => {
            if (data is not PointerEventData { button: PointerEventData.InputButton.Left } ||
                !option.Selectable.IsInteractable()) return;
            option.Selectable.Select();
            ExecuteEvents.Execute(option.Selectable.gameObject, new AxisEventData(EventSystem.current) {
                moveDir = MoveDirection.Right
            }, ExecuteEvents.moveHandler);
        });
        title.GetComponent<EventTrigger>().triggers.Add(click);
        return (title, option);
    }

    private void AddSwitch(Page page, RectTransform parent, float top, string key, string english, string chinese) =>
        AddRuleOption<bool>(page, parent, top, key, english, chinese, SwitchValues,
            value => value ? 1 : 0, index => index == 1, compact: page == _pages[1]);

    private static string[] SwitchValues() => [Pick("Off", "关闭"), Pick("On", "开启")];

    private void AddRuleOption<T>(Page page, RectTransform parent, float top, string key, string english, string chinese,
        Func<string[]> values, Func<T, int> toIndex, Func<int, T> fromIndex, bool compact = false) {
        var (read, write) = Bind<T>(key);
        var (title, option) = AddRow(page, parent, top, key, values(),
            index => Change(s => write(s, fromIndex(index))), compact);
        var opacity = option.Root.AddComponent<CanvasGroup>();
        page.RefreshRows.Add((settings, editable) => {
            title.text = Pick(english, chinese);
            option.SetValues(values());
            var value = read(settings);
            option.SetIndex(toIndex(value));
            opacity.alpha = value is false ? .52f : 1f;
            option.SetInteractable(editable);
        });
    }

    private void AddCoopActions(Page page) {
        var master = Stretch(page.Root, "Master", .19f, .81f);
        AddSwitch(page, master, 0f, nameof(IServerSettings.CoopActions), "Enable co-op actions", "合作动作总开关");
        Divider(page.Root, 75f);
        var columns = Stretch(page.Root, "Actions");
        columns.offsetMax = new Vector2(0f, -92f);
        var group = columns.gameObject.AddComponent<CanvasGroup>();
        var left = Stretch(columns, "Movement", .02f, .48f);
        var right = Stretch(columns, "Teamwork", .52f, .98f);
        const float stride = 76f;
        var line = CenteredMenuStyle.AddImage(columns, "Divider", Vector2.zero, new Vector2(2f, 5 * stride - 15f),
            new Color(.9f, .85f, .75f, .32f)).rectTransform;
        line.anchorMin = line.anchorMax = new Vector2(.5f, 1f);
        line.anchoredPosition = new Vector2(0f, -2.5f * stride + 6f);
        AddSwitch(page, left, 0f, nameof(IServerSettings.CoopBounce), "Bounce", "借力跳跃");
        AddSwitch(page, left, stride, nameof(IServerSettings.CoopHeal), "Heal ally", "援助回血");
        AddSwitch(page, left, 2 * stride, nameof(IServerSettings.CoopTether), "Silk tether", "灵丝牵引");
        AddSwitch(page, left, 3 * stride, nameof(IServerSettings.CoopHandhold), "Grab & throw", "抓起队友");
        AddSwitch(page, left, 4 * stride, nameof(IServerSettings.CoopCrawl), "Cocoon crawl", "救援茧蠕动");
        AddSwitch(page, right, 0f, nameof(IServerSettings.CoopGuard), "Shared parry", "协同格挡");
        AddSwitch(page, right, stride, nameof(IServerSettings.CoopClash), "Needle clash", "互相碰针");
        AddSwitch(page, right, 2 * stride, nameof(IServerSettings.CoopDuet), "Duet effects", "合奏共鸣特效");
        AddSwitch(page, right, 3 * stride, nameof(IServerSettings.CoopCrossSilk), "Crossed silk", "交叉丝线");
        AddSwitch(page, right, 4 * stride, nameof(IServerSettings.CoopSilkCombos), "Silk combos", "组合技能");

        page.RefreshRows.Add((s, _) => group.alpha = s.CoopActions ? 1f : .68f);
    }

    private void AddDropMultiplier(Page page, float top, string key, string english, string chinese) =>
        AddRuleOption<byte>(page, page.Root, top, key, english, chinese, () => DropMultiplierValues,
            value => ServerSettings.NormalizeDropMultiplier(value), index => (byte) index);

    private void AddEnemies(Page page) {
        EnemyHealthMode[] modes = [EnemyHealthMode.Default, EnemyHealthMode.Exponential, EnemyHealthMode.Linear, EnemyHealthMode.Fixed];
        AddRuleOption<byte>(page, page.Root, 14f, nameof(IServerSettings.EnemyHealthMode), "Enemy health", "怪物血量",
            () => Array.ConvertAll(modes, EnemyHealthCoop.ModeName),
            value => Array.IndexOf(modes, (EnemyHealthMode) value), index => (byte) modes[index]);

        var factor = Stretch(page.Root, "FactorRow");
        var (title, option) = AddRow(page, factor, 92f, "Factor", ["×1.0"], index => StepFactor(index - 1));
        var preview = Stretch(page.Root, "Health preview");
        Divider(preview, 0f);
        Divider(preview, 128f);
        var headers = new Text[4];
        var amounts = new Text[4];
        for (var i = 0; i < 4; i++) {
            var cell = Stretch(preview, "Players " + (i + 1), i / 4f, (i + 1) / 4f);
            headers[i] = Label(cell, "Players", 10f, 45f, 26, TextAnchor.MiddleCenter);
            headers[i].color = new Color(.76f, .8f, .85f);
            amounts[i] = Label(cell, "Multiplier", 57f, 55f, 37, TextAnchor.MiddleCenter);
            amounts[i].color = CenteredMenuStyle.Ivory;
            if (i > 0) {
                var line = CenteredMenuStyle.AddImage(cell, "Divider", Vector2.zero, new Vector2(2, 66),
                    new Color(1, 1, 1, .22f)).rectTransform;
                line.anchorMin = line.anchorMax = new Vector2(0f, 1f);
                line.anchoredPosition = new Vector2(0, -64f);
            }
        }
        page.RefreshRows.Add((s, editable) => {
            var mode = (EnemyHealthMode) s.EnemyHealthMode;
            var hasFactor = mode is EnemyHealthMode.Exponential or EnemyHealthMode.Linear or EnemyHealthMode.Fixed;
            factor.gameObject.SetActive(hasFactor);
            if (hasFactor) {
                var (min, max) = EnemyHealthCoop.FactorRange(mode);
                var n = Mathf.Clamp(EnemyHealthCoop.FactorTenths(s, mode), min, max);
                string Value(int delta) => $"×{Mathf.Clamp(n + delta, min, max) / 10f:0.0}";
                title.text = mode == EnemyHealthMode.Linear ? Pick("Per extra player", "每多一人增加") : Pick("Multiplier", "血量倍率");
                option.SetValues([Value(-1), Value(0), Value(1)]);
                option.SetIndex(1);
                option.SetInteractable(editable);
            }
            preview.anchoredPosition = new Vector2(0f, hasFactor ? -174f : -130f);
            string[] players = [Pick("Solo", "单人"), Pick("Two", "双人"), Pick("Three", "三人"), Pick("Four", "四人")];
            for (var i = 0; i < players.Length; i++) {
                headers[i].text = players[i];
                amounts[i].text = $"×{EnemyHealthCoop.HealthMultiplier(s, i):0.###}";
            }
        });

        AddDropMultiplier(page, 329f, nameof(IServerSettings.EnemyRosaryDropMultiplier), "Enemy rosary drops", "敌人念珠掉落量");
        AddDropMultiplier(page, 415f, nameof(IServerSettings.EnemyShellShardDropMultiplier), "Enemy shell shard drops", "敌人甲壳碎片掉落量");
    }

    private void ShowHint(string text) {
        _highlight.gameObject.SetActive(false);
        _hint.text = text;
    }

    private void ShowPageHint() => ShowHint(_current switch {
        0 => Pick("Adjust rescue, outfit and map sharing rules.", "调整救援、装扮和地图共享规则。"),
        1 => Pick("Choose which actions teammates can use.", "选择允许队友使用的合作动作。"),
        _ => HealthHint(Shown)
    });

    private void ShowRowHint(RectTransform row) {
        var reveal = !_highlight.gameObject.activeInHierarchy;
        _highlight.SetParent(row, false);
        _highlight.SetAsFirstSibling();
        _highlight.anchorMin = Vector2.zero;
        _highlight.anchorMax = Vector2.one;
        _highlight.offsetMin = _highlight.offsetMax = Vector2.zero;
        _highlight.gameObject.SetActive(true);
        if (reveal && _cursor != null && _cursor.isActiveAndEnabled) _cursor.SetTrigger("show");
        var key = row.name;
        var settings = Shown;
        if (_current == 1 && key != nameof(IServerSettings.CoopActions) && !settings.CoopActions) {
            _hint.text = Pick("Co-op actions are off. Your choices will apply when you turn them back on.",
                "合作动作已关闭。可以预先调整各项选择，重新开启后生效。");
            return;
        }
        _hint.text = key switch {
            nameof(IServerSettings.AskBeforeSteelSoulDeath) => Pick(
                "When the whole Steel Soul team falls, ask whether to reload before permanent death.",
                "钢魂模式下全队倒地时，先询问是否回档。\n放弃回档后才会进入永久死亡结算。"),
            nameof(IServerSettings.LocalClashHitstop) => Pick(
                "Only the player who clashes with an enemy pauses briefly. Teammates can keep moving and attacking.",
                "与敌人拼刀时，只有出手的玩家短暂停顿。\n队友可以继续移动和攻击。"),
            nameof(IServerSettings.IncreaseRescueHits) => Pick(
                "Start at 5 hits and add 2 per rescue, up to 13.\nReset to 5 when that player rests or the team wipes.",
                "首次破茧需 5 下，之后每次多 2 下，最多 13 下。\n获救者坐长椅或全队团灭后，恢复到 5 下。"),
            nameof(IServerSettings.DisplayNames) => Pick("Show player names above their heads.", "在角色头顶显示玩家昵称，方便在行动中辨认队友。"),
            nameof(IServerSettings.AllowSkins) => Pick("Let players show their chosen cloaks and hats.",
                "允许玩家展示在「角色装扮」中选择的斗篷和帽子。"),
            nameof(IServerSettings.AlwaysShowMapIcons) => Pick("Show every player's location even without a compass.",
                "开启后，无需装备罗盘也能在地图上看到队友的位置。"),
            nameof(IServerSettings.OnlyBroadcastMapIconWithCompass) => Pick(
                "When sharing for everyone is off, players with a compass equipped share their position.",
                "仅在关闭「全员共享地图位置」时生效。\n装备罗盘的玩家会向队友共享自己的位置。"),
            nameof(IServerSettings.CoopActions) => Pick("Turn all co-op actions on or off. Individual choices are kept.",
                "统一开启或暂停所有合作动作。\n关闭后仍保留每一项的选择。"),
            nameof(IServerSettings.CoopBounce) => Pick("Hold Co-op and Down to brace for a teammate's downstrike. In the air, just hold Co-op.",
                "在地面按住合作键和下方向架针，队友可以下劈借力。\n在空中只需按住合作键。"),
            nameof(IServerSettings.CoopHeal) => Pick("Face an injured ally and hold Co-op and Bind to heal up to two masks.",
                "面向受伤的队友，按住合作键再敷丝。\n消耗一次敷丝所需的灵丝，为对方最多恢复 2 格生命。"),
            nameof(IServerSettings.CoopTether) => Pick("Stand still and press Co-op and Up to pull a teammate. Unavailable during boss fights and locked encounters.",
                "站稳后按合作键和上方向，将队友拉到身边。\n首领战和锁门遭遇战中无法使用。"),
            nameof(IServerSettings.CoopHandhold) => Pick("Tap Co-op to grab an ally, then tap again to throw. Jump or press Co-op to escape.",
                "脱战后靠近队友，轻按合作键抓起，再按一次扔出。\n被抓的队友可以按跳跃或合作键挣脱。"),
            nameof(IServerSettings.CoopCrawl) => Pick("Move a rescue cocoon along safe ground without losing rescue progress.",
                "倒地后，可以在安全的地面上挪动救援茧。\n移动不会清空破茧进度。"),
            nameof(IServerSettings.CoopGuard) => Pick("Clash in melee to shield a nearby ally. Clash together against the same foe for a perfect parry.",
                "与敌人近战拼刀，短暂保护最近的队友。\n同时与同一敌人拼刀，还能触发双人完美格挡。"),
            nameof(IServerSettings.CoopClash) => Pick("Face each other and swing horizontally to make sparks without damage or recoil.",
                "与队友面对面横挥织针，让刀光碰出火花。\n双方都不会受伤，也不会被击退。"),
            nameof(IServerSettings.CoopDuet) => Pick("Play the needolin together at close range for a thread of silk and a short harmony.",
                "靠近队友一起演奏，让灵丝在两人之间共鸣。"),
            nameof(IServerSettings.CoopCrossSilk) => Pick("Hold Co-op and tap Attack to link to the nearest free ally. Either player can tap Co-op to cut the thread.",
                "按住合作键，轻按攻击，连上同房最近的空闲队友。\n连线不耗丝，任一方再按合作键即可断开。"),
            nameof(IServerSettings.CoopSilkCombos) => Pick("Combine Silk Skills, dashes and binds with a teammate. See the Co-op guide for timing.",
                "队友可以配合施放灵丝技能、冲刺或敷丝，触发双人招式。\n完整招式与触发时机见「联机手册」。"),
            nameof(IServerSettings.EnemyRosaryDropMultiplier) => Pick("Choose ×1, ×1.5 or ×2 for rosaries dropped by enemies.",
                "调整击败敌人后掉落的念珠数量。\n可选原量、1.5 倍或 2 倍。"),
            nameof(IServerSettings.EnemyShellShardDropMultiplier) => Pick("Choose ×1, ×1.5 or ×2 for shell shards dropped by enemies.",
                "调整击败敌人后掉落的甲壳碎片数量。\n可选原量、1.5 倍或 2 倍。"),
            _ => HealthHint(settings)
        };
    }

    private static string HealthHint(IServerSettings settings) {
        var mode = (EnemyHealthMode) settings.EnemyHealthMode;
        var scale = EnemyHealthCoop.Factor(settings, mode);
        return mode switch {
            EnemyHealthMode.Exponential => Pick($"Each extra player multiplies health by {scale:0.0}.",
                $"每多一位玩家，怪物血量就再乘以 {scale:0.0}。"),
            EnemyHealthMode.Fixed => Pick($"All party sizes use ×{scale:0.0} health.",
                $"无论房间有几人，怪物血量都固定为单人的 {scale:0.0} 倍。"),
            _ => Pick($"Each extra player adds {scale * 100:0}% of solo health.",
                $"每多一位玩家，怪物血量增加单人基础值的 {scale * 100:0}%。")
        };
    }

    private void StepFactor(int delta) {
        if (!CanEdit || delta == 0) return;
        var mode = (EnemyHealthMode) Own.EnemyHealthMode;
        var (min, max) = EnemyHealthCoop.FactorRange(mode);
        var current = EnemyHealthCoop.FactorTenths(Own, mode);
        var n = (byte) Mathf.Clamp(current + delta, min, max);
        if (n == current) {
            Refresh();
            return;
        }
        switch (mode) {
            case EnemyHealthMode.Exponential: Change(s => s.EnemyHealthExponentialFactor = n); break;
            case EnemyHealthMode.Linear: Change(s => s.EnemyHealthLinearFactor = n); break;
            case EnemyHealthMode.Fixed: Change(s => s.EnemyHealthFixedFactor = n); break;
        }
    }
}
