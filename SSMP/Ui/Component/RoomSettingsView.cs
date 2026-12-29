using System;
using System.Collections.Generic;
using SSMP.Api.Server;
using SSMP.Game.Client;
using SSMP.Game.Settings;
using SSMP.Ui.Util;
using SSMP.Util;
using UnityEngine;
using UnityEngine.UI;
using static SSMP.Util.Lang;

namespace SSMP.Ui.Component;

internal sealed class RoomSettingsView {
    private const float RowHeight = 30f;
    private const float RuleRowHeight = 36f;
    private const float CheckpointHeight = 24f;
    private const float RuleGroupGap = 7f;
    private const float ValueLeft = .62f;
    private const float ValueRight = .91f;
    private static readonly string[] DropMultiplierValues = ["×1", "×1.5", "×2"];
    private readonly ModSettings _settings;
    private readonly bool _allowOfflineChanges;
    private readonly Transform _box;
    private readonly RectTransform _content;
    private readonly NativeMenuOption _category;
    private readonly Page _rules;
    private readonly Text _status, _checkpoint;
    private float _nextCheckpointRefresh;
    private readonly List<Page> _pages = [];
    private int _current;
    private RoomSettingsLink? _room;

    private sealed class Page(string english, string chinese, RectTransform root) {
        public string Name => Pick(english, chinese);
        public RectTransform Root { get; } = root;
        public RectTransform RowParent { get; set; } = root;
        public float Height;
        public readonly List<Action<IServerSettings, bool>> RefreshRows = [];
    }

    private ServerSettings Own => _settings.ServerSettings ??= new ServerSettings();
    private bool CanEdit => _room != null && (_room.IsHosting() || (_allowOfflineChanges && !_room.IsConnected()));

    public RoomSettingsView(Transform box, ModSettings settings, bool allowOfflineChanges = true) {
        _settings = settings;
        _allowOfflineChanges = allowOfflineChanges;
        _box = box;
        _status = Label(box, "Authority", "", .03f, .97f, 35f, TextAnchor.MiddleCenter, fontSize: 15, height: 24f);

        var body = Stretch(box, "RoomSettingsBody");
        body.offsetMax = new Vector2(0f, -65f);
        _content = SettingsPanel.CreateScrollingPage(body);
        var rules = _rules = AddPage("Room rules", "房间规则");
        AddSwitch(rules, nameof(IServerSettings.AskBeforeSteelSoulDeath),
            "Ask before permanent Steel Soul death", "钢魂结算前询问回档");
        _checkpoint = Label(rules.Root, "SteelCheckpoint", "", .03f, ValueRight, rules.Height, height: CheckpointHeight);
        rules.RowParent = Stretch(rules.Root, "RulesBelowCheckpoint");
        AddSwitch(rules, nameof(IServerSettings.LocalClashHitstop),
            "Clash hitstop only for the striker", "拼刀顿帧只停自己");
        AddSwitch(rules, nameof(IServerSettings.IncreaseRescueHits),
            "Increase hits after each rescue", "破茧所需次数递增");
        rules.Height += RuleGroupGap;
        AddDropMultiplier(rules, nameof(IServerSettings.EnemyRosaryDropMultiplier),
            "Enemy rosary drops", "敌人念珠掉落量");
        AddDropMultiplier(rules, nameof(IServerSettings.EnemyShellShardDropMultiplier),
            "Enemy shell shard drops", "敌人甲壳碎片掉落量");
        rules.Height += RuleGroupGap;
        AddSwitch(rules, nameof(IServerSettings.DisplayNames), "Player names", "显示玩家名称");
        AddSwitch(rules, nameof(IServerSettings.AllowSkins), "Cloaks and hats", "允许斗篷和帽子");
        AddSwitch(rules, nameof(IServerSettings.AlwaysShowMapIcons), "Share all map locations", "全员共享地图位置");
        AddSwitch(rules, nameof(IServerSettings.OnlyBroadcastMapIconWithCompass), "Share with compass if above is off", "关闭全员共享时，罗盘可共享");

        AddCoopActions(AddPage("Co-op actions", "合作动作"));
        AddEnemyHealth(AddPage("Enemy health", "怪物血量"));
        _category = Option(box, "Category", CategoryNames(), .08f, .92f, 0f, SelectPage, fontSize: 21, height: 38f);
        Refresh();
    }

    public void SetRoomSettings(RoomSettingsLink? room) {
        if (_room != null) _room.Joined.ChangeEvent -= OnChanged;
        _room = room;
        if (_room != null) _room.Joined.ChangeEvent += OnChanged;
        Refresh();
    }

    private void OnChanged(string _) => ThreadUtil.RunActionOnMainThread(() => {
        if (_box != null && _box.gameObject.activeInHierarchy) Refresh();
    });

    public void Refresh() {
        var editable = CanEdit;
        var shown = editable || _room == null ? Own : _room.Joined;
        var page = _pages[_current];
        _status.text = _room?.IsHosting() == true ? Pick("Changes apply to everyone", "房主更改对全员生效")
            : editable ? Pick("Used when you host", "下次开房时生效") : Pick("Set by the host · View only", "房主设置 · 只读");
        _category.SetValues(CategoryNames());
        _category.SetIndex(_current);
        for (var i = 0; i < _pages.Count; i++) _pages[i].Root.gameObject.SetActive(i == _current);
        foreach (var refresh in page.RefreshRows) refresh(shown, editable);
        if (page == _rules) RefreshCheckpoint();
        else _content.sizeDelta = new Vector2(0f, page.Height);
    }

    internal void TickCheckpoint() {
        if (_rules.Root.gameObject.activeInHierarchy && Time.unscaledTime >= _nextCheckpointRefresh) RefreshCheckpoint();
    }

    private void RefreshCheckpoint() {
        _nextCheckpointRefresh = Time.unscaledTime + 1f;
        var location = _room?.SteelCheckpoint?.Invoke();
        var hasCheckpoint = !string.IsNullOrEmpty(location);
        _checkpoint.gameObject.SetActive(hasCheckpoint);
        if (hasCheckpoint) _checkpoint.text = Pick($"Co-op save · {location}", $"联机存档 · {location}");
        var height = hasCheckpoint ? CheckpointHeight : 0f;
        _rules.RowParent.anchoredPosition = new Vector2(0f, -height);
        _content.sizeDelta = new Vector2(0f, _rules.Height + height);
    }

    private string[] CategoryNames() {
        var names = new string[_pages.Count];
        for (var i = 0; i < names.Length; i++) names[i] = $"{_pages[i].Name}   {i + 1}/{names.Length}";
        return names;
    }

    private void SelectPage(int index) {
        _current = index;
        _content.anchoredPosition = Vector2.zero;
        Refresh();
    }

    private Page AddPage(string english, string chinese) {
        var page = new Page(english, chinese, Stretch(_content, english));
        _pages.Add(page);
        return page;
    }

    private static RectTransform Stretch(Transform parent, string name) {
        var rect = (RectTransform) new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static Text Label(Transform parent, string name, string value, float left, float right,
        float top, TextAnchor alignment = TextAnchor.MiddleLeft, int fontSize = 14, float height = RowHeight) =>
        WaitingRoomPanel.CreateLabel(parent, name, value, new Vector2(left, 1f), new Vector2(right, 1f),
            new Vector2(0f, height - 2f), new Vector2(0f, -top), fontSize, Color.white, alignment);

    private static NativeMenuAction Button(
        Transform parent, string name, string value, float left, float right, float top, Action click
    ) {
        var action = SettingsPanel.CreateAction(parent, name, value, new Vector2(left, 1f), new Vector2(right, 1f), click);
        var rect = (RectTransform) action.Root.transform;
        rect.offsetMin = new Vector2(0f, -top - RowHeight + 3f);
        rect.offsetMax = new Vector2(0f, -top);
        return action;
    }

    private static NativeMenuOption Option(
        Transform parent, string name, string[] values, float left, float right, float top, Action<int> change,
        int fontSize = 15, float height = RowHeight
    ) {
        var option = NativeMenuOption.Create(parent, name, values, 0, change, fontSize);
        var rect = (RectTransform) option.Root.transform;
        rect.anchorMin = new Vector2(left, 1f);
        rect.anchorMax = new Vector2(right, 1f);
        SettingsPanel.PlaceInRow(option.Root, top, height - 3f);
        return option;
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

    private void AddSwitch(Page page, string key, string english, string chinese) =>
        AddRuleOption<bool>(page, key, english, chinese, SwitchValues, value => value ? 1 : 0, index => index == 1);

    private static string[] SwitchValues() => [Pick("Off", "关闭"), Pick("On", "开启")];

    private void AddCoopActions(Page page) {
        AddSwitch(page, nameof(IServerSettings.CoopActions), "Enable co-op actions", "合作动作总开关");
        page.Height += RuleGroupGap;
        AddSwitch(page, nameof(IServerSettings.CoopBounce), "Teammate bounce", "借力跳跃");
        AddSwitch(page, nameof(IServerSettings.CoopHeal), "Heal a teammate", "援助回血");
        AddSwitch(page, nameof(IServerSettings.CoopDuet), "Needolin duet effects", "合奏共鸣特效");
        AddSwitch(page, nameof(IServerSettings.CoopTether), "Silk tether", "灵丝牵引");
        AddSwitch(page, nameof(IServerSettings.CoopHandhold), "Grab and throw", "抓起队友");
        AddSwitch(page, nameof(IServerSettings.CoopGuard), "Shared parry", "协同格挡");
        AddSwitch(page, nameof(IServerSettings.CoopCrawl), "Cocoon crawl", "救援茧蠕动");
        AddSwitch(page, nameof(IServerSettings.CoopClash), "Needle clash", "互相碰针");
        AddSwitch(page, nameof(IServerSettings.CoopCrossSilk), "Crossed silk", "交叉丝线");
        AddSwitch(page, nameof(IServerSettings.CoopSilkCombos), "Silk combos", "组合技能");
        const float helpHeight = 22 * RowHeight;
        var note = Label(page.Root, "CoopHelp", "", .03f, .97f, page.Height, TextAnchor.UpperLeft, height: helpHeight);
        page.RefreshRows.Add((settings, _) => {
            note.text = (!settings.CoopActions
                ? Pick("Actions off. Your choices above are saved.", "合作动作已关闭，保留各项设置。")
                : Pick("Hold co-op in air or with Down on ground to brace. Add Bind to heal.\n" +
                    "Stand still and press co-op + Up to pull a teammate. Jump to cancel.\n" +
                    "With Grab and throw on, you catch them on arrival if safe.\n" +
                    "Tethers are disabled during boss fights and locked encounters.\n" +
                    "Tap co-op to grab, then tap again to throw. Jump to break free.\n" +
                    "If you have enough silk, the rider casts Sharpdart using your silk.\n" +
                    "Clash with an enemy in melee to shield the nearest ally within 6 units.\n" +
                    "Blocks one melee hit for 0.8s. No cooldown. Projectiles do not count.\n" +
                    "Linked? Shield whoever has less health for 1s. Ties favor your ally.\n" +
                    "Linked shields recharge in 2s. A block spends 1 silk each if available.\n" +
                    "Both clash with the same enemy in melee within 0.3s for a perfect parry.\n" +
                    "Each gains 1 silk and the enemy takes one extra needle strike.\n" +
                    "In a cocoon, move sideways, tap Up to hop or attack to wiggle.\n" +
                    "Face each other and swing horizontally to clash without taking damage.\n" +
                    "Hold co-op and tap Attack to link to the nearest free ally in the room.\n" +
                    "No range, time or silk cost. Either player can tap co-op to cut.\n" +
                    "Join an active Thread Storm with Thread Storm or Sharpdart.\n" +
                    "For a 3s web, cast within 0.5s of each other or cast solo while linked.\n" +
                    "While linked, dash apart within 0.5s of each other for Snap Slash.\n" +
                    "Bind as an ally binds or within 1.5s after they heal to share a shield.",
                    "空中长按合作键架针，地面加按下。队友可连续下劈借力。合作键＋回血援助。\n" +
                    "站稳后按合作键＋上掷出织针，命中后自动把队友拉到身边。\n" +
                    "开启抓取且安全时自动抓起队友，再按合作键扔出。途中可按跳跃取消。\n" +
                    "首领战和锁门遭遇战中无法牵引。\n" +
                    "轻按合作键抓起队友，再按一次扔出。队友可按跳跃或合作键挣脱。\n" +
                    "你的灵丝足够时，扔出的队友会使出「丝刃冲刺」，只消耗你的灵丝。\n" +
                    "与敌人近战拼刀，保护 6 单位内最近的队友 0.8 秒，无冷却。\n" +
                    "护丝只挡一次能拼刀的近战攻击。飞行道具和丝技格挡不触发守护。\n" +
                    "交叉丝线连通时，保护两人中血量较少的一方 1 秒，同血优先队友。\n" +
                    "连线守护每人冷却 2 秒，挡下攻击时有灵丝的玩家各消耗 1 点。\n" +
                    "两人在 0.3 秒内分别与同一敌人拼刀，触发双人完美格挡。\n" +
                    "双方各回 1 点灵丝，对该敌人追加一次织针攻击，无需连线。\n" +
                    "在茧里左右移动，按上轻蹦，按攻击晃动。\n" +
                    "面对面横挥织针可碰出火花，双方都不会因此受伤。\n" +
                    "按住合作键轻按攻击，自动连上同场景最近的空闲队友。\n" +
                    "连线不耗丝，可穿墙，不限距离和时长。任一方再按合作键断开。\n" +
                    "队友的灵丝风暴持续时，可同招合体或用丝刃冲刺穿入。\n" +
                    "两人在 0.5 秒内施放丝技可触发天罗地网，持续 3 秒。连线后一人即可。\n" +
                    "连线后，两人在 0.5 秒内分别向外冲刺可使出断弦斩。\n" +
                    "附近队友敷丝时或回血后 1.5 秒内，接着敷丝即可结茧，共挡一击。")) +
                "\n" + Pick("Rebind in Pause → Co-op save → Co-op key.", "改键请前往「暂停 → 联机存档 → 合作键」。");
        });
        page.Height += helpHeight;
    }

    private void AddDropMultiplier(Page page, string key, string english, string chinese) =>
        AddRuleOption<byte>(page, key, english, chinese, () => DropMultiplierValues,
            value => ServerSettings.NormalizeDropMultiplier(value), index => (byte) index);

    private void AddRuleOption<T>(Page page, string key, string english, string chinese,
        Func<string[]> values, Func<T, int> toIndex, Func<int, T> fromIndex
    ) {
        var (read, write) = Bind<T>(key);
        var title = Label(page.RowParent, key + "Label", "", .03f, .60f, page.Height, fontSize: 17, height: RuleRowHeight);
        title.resizeTextForBestFit = true;
        title.resizeTextMinSize = 14;
        title.resizeTextMaxSize = title.fontSize;
        var option = Option(page.RowParent, key, values(), ValueLeft, ValueRight, page.Height,
            index => Change(s => write(s, fromIndex(index))), fontSize: 18, height: RuleRowHeight);
        page.RefreshRows.Add((settings, editable) => {
            title.text = Pick(english, chinese);
            option.SetValues(values());
            option.SetIndex(toIndex(read(settings)));
            option.SetInteractable(editable);
        });
        page.Height += RuleRowHeight;
    }

    private void AddEnemyHealth(Page page) {
        EnemyHealthMode[] modes = [EnemyHealthMode.Default, EnemyHealthMode.Exponential, EnemyHealthMode.Linear, EnemyHealthMode.Fixed];
        var modeLabel = Label(page.Root, "ModeLabel", "", .03f, .52f, 0f);
        var modeOption = Option(page.Root, "Mode", Array.ConvertAll(modes, EnemyHealthCoop.ModeName),
            .55f, .97f, 0f, index => Change(s => s.EnemyHealthMode = (byte) modes[index]));
        var factor = Stretch(page.Root, "FactorRow");
        var factorLabel = Label(factor, "Label", "", .03f, .25f, RowHeight);
        var less = Button(factor, "Less", "−", .26f, .36f, RowHeight, () => Change(s => StepFactor(s, -1)));
        var value = Label(factor, "Value", "", .36f, .52f, RowHeight, TextAnchor.MiddleCenter);
        var more = Button(factor, "More", "+", .52f, .62f, RowHeight, () => Change(s => StepFactor(s, 1)));
        var twoPlayers = Label(factor, "TwoPlayers", "", .64f, .97f, RowHeight, TextAnchor.MiddleRight);
        var note = Label(page.Root, "Description", "", .03f, .97f, 2 * RowHeight, TextAnchor.UpperLeft);
        note.rectTransform.sizeDelta = new Vector2(0f, 3 * RowHeight);
        page.RefreshRows.Add((s, editable) => {
            var mode = (EnemyHealthMode) s.EnemyHealthMode;
            modeLabel.text = Pick("Scaling mode", "血量算法");
            modeOption.SetValues(Array.ConvertAll(modes, EnemyHealthCoop.ModeName));
            modeOption.SetIndex(Array.IndexOf(modes, mode));
            modeOption.SetInteractable(editable);
            var hasFactor = mode is EnemyHealthMode.Exponential or EnemyHealthMode.Linear or EnemyHealthMode.Fixed;
            factor.gameObject.SetActive(hasFactor);
            if (hasFactor) {
                var (min, max) = EnemyHealthCoop.FactorRange(mode);
                var n = Mathf.Clamp(EnemyHealthCoop.FactorTenths(s, mode), min, max);
                factorLabel.text = Pick("Multiplier", "倍率");
                value.text = (n / 10f).ToString("0.0");
                var two = EnemyHealthCoop.HealthMultiplier(s, 1);
                twoPlayers.text = Pick($"Two players ×{two:0.##}", $"两个人 ×{two:0.##}");
                less.SetInteractable(editable && n > min);
                more.SetInteractable(editable && n < max);
            }
            note.rectTransform.anchoredPosition = new Vector2(0f, -(hasFactor ? 2 : 1) * RowHeight);
            note.text = EnemyHealthCoop.Describe(s);
        });
        page.Height = 5 * RowHeight;
    }

    private static void StepFactor(ServerSettings settings, int delta) {
        var mode = (EnemyHealthMode) settings.EnemyHealthMode;
        var (min, max) = EnemyHealthCoop.FactorRange(mode);
        var n = (byte) Mathf.Clamp(EnemyHealthCoop.FactorTenths(settings, mode) + delta, min, max);
        switch (mode) {
            case EnemyHealthMode.Exponential: settings.EnemyHealthExponentialFactor = n; break;
            case EnemyHealthMode.Linear: settings.EnemyHealthLinearFactor = n; break;
            case EnemyHealthMode.Fixed: settings.EnemyHealthFixedFactor = n; break;
        }
    }
}
