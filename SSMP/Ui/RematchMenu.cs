using System;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using SSMP.Game.Client;
using SSMP.Game.Client.Save;
using SSMP.Ui.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static SSMP.Util.Lang;

namespace SSMP.Ui;

internal sealed class RematchMenu {
    internal static string Title => Pick("Boss rematch", "首领重战");
    internal static bool InPause => UIManager.instance is { uiState: UIState.PAUSED, menuState: MainMenuState.PAUSE_MENU };

    private const int PageSize = 6;
    private readonly CoopSave _save;
    private readonly RectTransform _root, _panel;
    private readonly Text _title, _subtitle, _note, _summary, _detail, _order;
    private readonly Animator? _fleur;
    private readonly (Text Number, Text Name)[] _lines = new (Text, Text)[PageSize];
    private readonly (Text Name, NativeMenuOption Value)[] _options;
    private readonly NativeMenuOption _pages;
    private readonly NativeMenuAction _add, _undo, _first, _second, _last;
    private readonly List<Selectable> _links = new();
    private readonly List<string> _series = new();
    private readonly RematchMode[] _modes = [RematchMode.Single, RematchMode.Series, RematchMode.Rush];
    private (string Id, string Name)[] _choices = [];
    private string[] _route = [];
    private RematchPhase _phase;
    private RematchPlan? _plan;
    private RematchMode _mode;
    private int _boss, _health, _damage, _page, _opened, _count, _total;
    private bool _editing, _ready, _waitForRelease, _enabled, _wasInputActive, _pauseAllowed, _cursor;
    private CanvasGroup? _pause;
    private MenuButton? _entry;
    private HeroController? _hero;
    private InputHandler? _input;
    private Transform? _previousMenu;
    private TimeManager.TimeControlInstance? _hold;
    private Action? _pending;

    internal bool IsOpen => _root.gameObject.activeSelf;
    private bool Current => _phase == _save.RematchState && ReferenceEquals(_plan, _save.RematchPlan);
    private bool CanAct => IsOpen && Current && Application.isFocused &&
        _pending == null && !_waitForRelease && _opened != Time.frameCount && !CoopMessageBox.IsOpen;

    internal RematchMenu(Transform canvas, CoopSave save) {
        _save = save;
        _root = new GameObject("SSMP Boss rematch", typeof(RectTransform)).GetComponent<RectTransform>();
        _root.SetParent(canvas, false);
        _root.gameObject.SetActive(false);
        _root.anchorMin = Vector2.zero;
        _root.anchorMax = Vector2.one;
        _root.offsetMin = _root.offsetMax = Vector2.zero;
        var layer = _root.gameObject.AddComponent<Canvas>();
        layer.overrideSorting = true;
        layer.sortingOrder = 30400;
        _root.gameObject.AddComponent<GraphicRaycaster>();
        _root.gameObject.AddComponent<Image>().color = new Color(.016f, .025f, .052f, .975f);
        _panel = new GameObject("Challenge", typeof(RectTransform)).GetComponent<RectTransform>();
        _panel.SetParent(_root, false);
        _panel.sizeDelta = new Vector2(1360, 960);
        _title = Label("Title", 0, 345, 1080, 80, 54);
        _fleur = ConnectInterfaceHelpers.AddNativeFleur(_title.rectTransform, 35);
        _subtitle = Label("Status", 0, 244, 1170, 68, 31);
        _subtitle.color = CenteredMenuStyle.Ivory;
        _summary = Label("Summary", -296, 84, 552, 160, 38);
        _detail = Label("Difficulty", -296, -65, 548, 110, 28);
        _detail.color = CenteredMenuStyle.Ivory;
        _note = Label("Rules", 0, -269, 1180, 104, 24);
        _note.color = new Color(.83f, .85f, .91f);
        _note.supportRichText = true;
        var trim = new Color(1, 1, 1, .35f);
        CenteredMenuStyle.AddImage(_panel, "Divider", new Vector2(20, 0), new Vector2(1, 380), trim);
        foreach (var y in new[] { 201, -201 }) {
            CenteredMenuStyle.AddImage(_panel, "Rule", new Vector2(0, y), new Vector2(1180, 1), trim);
            CenteredMenuStyle.AddDiamond(_panel, "Silk", new Vector2(20, y), 12, Color.white);
        }
        _order = Label("Fight order", 325, 160, 510, 44, 28);
        _order.color = CenteredMenuStyle.Ivory;
        for (var i = 0; i < _lines.Length; i++) {
            var y = 106 - 43 * i;
            _lines[i] = (Label("Index", 100, y, 66, 40, 23), Label("Boss", 374, y, 425, 40, 27, TextAnchor.MiddleLeft));
        }
        _options = [
            Option("Mode", 140, [""], i => { _mode = _modes[i]; _page = 0; Render(); }),
            Option("Boss", 65, [""], i => { _boss = i; Render(); }),
            Option("Health", -10, Multipliers(5), i => _health = (i + 1) * 5),
            Option("Damage", -85, Multipliers(10), i => _damage = (i + 2) * 5)
        ];
        _pages = NativeMenuOption.Create(_panel, "Page", [""], 0, index => { _page = index; ShowRoute(); }, 23);
        Place(_pages.Root, 324, -160, 290, 45);
        _add = Button("Add", -430, -157, 240, 26, () => {
            _series.Add(_choices[_boss].Id);
            ShowTail();
        });
        _undo = Button("Undo", -164, -157, 240, 26, () => {
            _series.RemoveAt(_series.Count - 1);
            ShowTail();
        });
        _first = Button("Primary", -389, -375, 340, 32, Primary);
        _second = Button("Change", 0, -375, 345, 32, () => Edit(_save.RematchPlan));
        _last = Button("Back", 389, -375, 340, 32, Back);
    }

    private static void Place(GameObject obj, int x, int y, int width, int height) {
        var rect = (RectTransform) obj.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private Text Label(string name, int x, int y, int width, int height, int size, TextAnchor align = TextAnchor.MiddleCenter) {
        var text = NativeMenuAction.CreateLabel(_panel, name, "", size);
        Place(text.gameObject, x, y, width, height);
        text.alignment = align;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 18;
        text.resizeTextMaxSize = size;
        return text;
    }

    private (Text, NativeMenuOption) Option(string name, int y, string[] values, Action<int> set) {
        var label = Label(name, -492, y, 197, 54, 26, TextAnchor.MiddleLeft);
        label.color = CenteredMenuStyle.Ivory;
        var option = NativeMenuOption.Create(_panel, name, values, 0, i => {
            if (_editing && IsOpen) set(i);
        }, 27);
        Place(option.Root, -202, y, 358, 52);
        var value = option.Root.GetComponentInChildren<Text>(true);
        if (value != null) {
            value.rectTransform.offsetMin = new Vector2(30, 0);
            value.rectTransform.offsetMax = new Vector2(-30, 0);
            value.horizontalOverflow = HorizontalWrapMode.Wrap;
            value.verticalOverflow = VerticalWrapMode.Truncate;
            value.resizeTextForBestFit = true;
            value.resizeTextMinSize = 16;
            value.resizeTextMaxSize = 27;
        }
        return (label, option);
    }

    private NativeMenuAction Button(string name, int x, int y, int width, int size, Action run) {
        var button = NativeMenuAction.Create(_panel, name, "", () => {
            if (!CanAct) return;
            _opened = Time.frameCount;
            run();
        }, size);
        Place(button.Root, x, y, width, 56);
        return button;
    }

    private static string Scale(int value) => $"{value / 10f:0.0}×";

    private static string[] Multipliers(int first) =>
        Enumerable.Range(first / 5, (50 - first) / 5 + 1).Select(i => Scale(i * 5)).ToArray();

    private static string ModeName(RematchMode mode) => mode switch {
        RematchMode.Single => Pick("Single fight", "单场挑战"),
        RematchMode.Series => Pick("Custom series", "自选连战"),
        _ => Pick("Boss Rush", "全部连战")
    };

    private void ShowTail() {
        _page = System.Math.Max(0, _series.Count - 1) / PageSize;
        Render();
    }

    private void Edit(RematchPlan? current) {
        _choices = _save.QuickIsHost && _save.RematchAvailable ? _save.RematchChoices() : [];
        _editing = _choices.Length > 0;
        if (!_editing) {
            Render();
            return;
        }
        _page = 0;
        _mode = current?.Mode ?? RematchMode.Single;
        _boss = System.Math.Max(0, Array.FindIndex(_choices, b => b.Id == current?.Bosses.FirstOrDefault()));
        _health = current?.Health ?? _save.RematchDefaultHealth;
        _damage = current?.Damage ?? 10;
        _series.Clear();
        if (current?.Mode == RematchMode.Series) {
            _series.AddRange(current.Bosses.Where(id => _choices.Any(choice => choice.Id == id)));
        }
        _options[0].Name.text = Pick("Mode", "挑战方式");
        _options[0].Value.SetValues(_modes.Select(ModeName).ToArray());
        _options[0].Value.SetIndex(Array.IndexOf(_modes, _mode));
        _options[1].Name.text = Pick("Boss", "首领");
        _options[1].Value.SetValues(_choices.Select(b => b.Name).ToArray());
        _options[1].Value.SetIndex(_boss);
        _options[2].Name.text = Pick("Enemy health", "敌人血量");
        _options[2].Value.SetIndex(_health / 5 - 1);
        _options[3].Name.text = Pick("Enemy damage", "敌人伤害");
        _options[3].Value.SetIndex(_damage / 5 - 2);
        Render();
        _options[0].Value.Selectable.Select();
    }

    private void Render() {
        var series = _editing && _mode == RematchMode.Series;
        var results = _phase == RematchPhase.Results && !_editing;
        var invite = _phase == RematchPhase.Inviting;
        var active = _phase is RematchPhase.Loading or RematchPhase.Fighting or RematchPhase.Returning;
        _ready = _save.RematchReady;
        _count = _save.RematchCount;
        _total = _save.RematchTotal;
        _route = !_editing ? _plan?.Bosses ?? [] : _mode switch {
            RematchMode.Single => [_choices[_boss].Id],
            RematchMode.Series => _series.ToArray(),
            _ => _choices.Select(b => b.Id).ToArray()
        };

        _title.text = results ? Pick("Challenge results", "挑战结果") : invite ? Pick("Ready to fight?", "确认出战") : Title;
        _summary.text = _detail.text = "";
        var primary = "";
        var back = Pick("Back", "返回");
        var note = Pick("No rewards or story progress. Each fight restores your starting supplies and rosaries. Steel Soul is unavailable.",
            "重战不发放奖励，不推进剧情。每场都恢复出发时的消耗品和念珠。钢魂存档不开放重战。");
        if (_editing) {
            _subtitle.text = series
                ? Pick("Queue 2 to 12 fights in order. Repeats are allowed.", "按顺序添加 2 到 12 场挑战，可以重复选择同一首领。")
                : _mode == RematchMode.Single
                    ? Pick("Choose a boss defeated in the host’s world.", "选择房主世界已经击败的首领")
                    : Pick("Face every unlocked boss in order.", "依次挑战所有已解锁的首领。");
            primary = Pick("Invite everyone", "邀请全队");
            note += "\n" + Pick("Gather together outside the arenas. Enemy damage rounds up. A wipe ends the run.",
                "全员在挑战场地以外的同一房间集合。敌人伤害向上取整，团灭后结束挑战。");
        } else if (_plan is { Bosses.Length: > 0 } plan) {
            var fight = Mathf.Clamp(_save.RematchIndex, 0, _route.Length - 1);
            var boss = RematchCatalog.NameOf(_route[fight]);
            var hp = Scale(plan.Health);
            var hit = Scale(plan.Damage);
            _subtitle.text = $"{ModeName(plan.Mode)}     ·     {fight + 1} / {_route.Length}     ·     {boss}";
            _detail.text = Pick($"Enemy health   {hp}\nEnemy damage   {hit}   (rounded up)",
                $"敌人血量   {hp}\n敌人伤害   {hit}   （向上取整）");
            if (invite) {
                _summary.text = Pick($"Ready   {_count} / {_total}", $"已准备   {_count} / {_total}");
                primary = _ready ? Pick("Ready", "已准备") : Pick("Ready up", "确认准备");
                back = _save.QuickIsHost ? Pick("Cancel invitation", "取消邀请") : Pick("Decline", "取消出战");
                note += "\n" + Pick("Everyone must confirm. Players who join after the start wait for the next run.",
                    "全员确认后一起出发。开战后新加入的队友等下一场。");
            } else if (results) {
                _summary.text = _save.RematchResult;
                if (_save.QuickIsHost) primary = Pick("Try again", "再来一次");
                back = Pick("Return", "返回冒险");
                note = Pick("Best times are kept for the same team, lineup and difficulty. Loading and room pauses do not count.",
                    "同一队伍、出战顺序和难度的最佳成绩单独记录。转场和全房暂停不计时。");
                if (_save.RematchNotice.Length != 0) note = _save.RematchNotice;
            } else if (active) {
                _summary.text = _phase switch {
                    RematchPhase.Loading => Pick("Entering the arena", "正在入场"),
                    RematchPhase.Returning => Pick("Returning", "正在返回"),
                    _ => Pick("Challenge in progress", "挑战进行中")
                };
                if (_phase != RematchPhase.Returning) primary = Pick("End challenge", "退出挑战");
                note = Pick("Ending the challenge takes everyone back to the starting point without recording a time.",
                    "退出挑战后全队回到出发点，本次挑战不记成绩。");
            }
        } else {
            _subtitle.text = _save.RematchUnavailableReason;
            if (_subtitle.text.Length == 0) _subtitle.text = !_save.QuickIsHost
                ? Pick("The host can invite you to a rematch.", "请等待房主发出重战邀请。")
                : Pick("No compatible bosses defeated yet.", "房主世界还没有可重战的首领。");
            _summary.text = Pick("Fight together", "全队出战");
            _detail.text = Pick("You can return to your adventure after a victory or a wipe.", "胜利或团灭后可回到出发点。");
        }
        _note.text = ChineseLineBreaks.MarkFor(_note, note);

        _links.Clear();
        for (var i = 0; i < _options.Length; i++) {
            var visible = _editing && (i != 1 || _mode != RematchMode.Rush);
            _options[i].Name.gameObject.SetActive(visible);
            _options[i].Value.Root.SetActive(visible);
            if (visible) _links.Add(_options[i].Value.Selectable);
        }
        Show(_add, Pick("Add fight", "添加一场"), series, _series.Count < 12);
        Show(_undo, Pick("Undo last", "撤回末场"), series, _series.Count > 0);
        ShowRoute();
        if (_pages.Root.activeSelf) _links.Add(_pages.Selectable);

        var change = results && _save.QuickIsHost && _save.RematchAvailable;
        var start = primary.Length > 0;
        var canStart = !(invite && _ready) && (!series || _series.Count >= 2);
        Show(_first, primary, start, canStart);
        Show(_second, Pick("Change lineup", "重新选战"), change, true);
        Show(_last, back, true, true);
        Place(_first.Root, change ? -389 : -245, -375, 360, 56);
        Place(_last.Root, change ? 389 : start ? 245 : 0, -375, 360, 56);
        Link();
    }

    private void ShowRoute() {
        var browse = _editing && _mode == RematchMode.Single;
        var count = browse ? _choices.Length : _route.Length;
        var pages = System.Math.Max(1, (count + PageSize - 1) / PageSize);
        _page = browse ? _boss / PageSize : Mathf.Clamp(_page, 0, pages - 1);
        _order.text = browse ? Pick($"Unlocked   ·   {count}", $"可重战首领   ·   {count}") :
            count > 0 ? Pick($"Fight order   ·   {count}", $"出战顺序   ·   {count}") : Pick("Fight order", "出战顺序");
        var highlight = browse ? _boss : _editing ? -1 : _save.RematchIndex;
        for (var i = 0; i < _lines.Length; i++) {
            var (number, name) = _lines[i];
            var index = i + _page * PageSize;
            number.text = index < count ? $"{index + 1:00}" : "";
            name.text = index >= count ? "" : browse ? _choices[index].Name : RematchCatalog.NameOf(_route[index]);
            if (count == 0 && i == 0) name.text = _editing ? Pick("Add your first fight", "请添加第一场挑战") : "—";
            number.color = index == highlight ? Color.white : CenteredMenuStyle.Muted;
            name.color = index == highlight ? new Color(1f, .86f, .65f) : Color.white;
        }
        _pages.Root.SetActive(!browse && pages > 1);
        if (!_pages.Root.activeSelf) return;
        _pages.SetValues(Enumerable.Range(1, pages).Select(i => $"{i} / {pages}").ToArray());
        _pages.SetIndex(_page);
    }

    private void Show(NativeMenuAction button, string text, bool visible, bool enabled) {
        button.Root.SetActive(visible);
        if (!visible) return;
        button.SetText(text);
        button.SetInteractable(enabled);
        if (enabled) _links.Add(button.Selectable);
    }

    private void Link() {
        var footer = _links.IndexOf(_last.Selectable);
        while (footer > 0 && (_links[footer - 1] == _first.Selectable || _links[footer - 1] == _second.Selectable)) footer--;
        for (var i = 0; i < _links.Count; i++) {
            var item = _links[i];
            var row = i >= footer;
            item.navigation = new Navigation {
                mode = Navigation.Mode.Explicit,
                selectOnUp = _links[(i + _links.Count - 1) % _links.Count],
                selectOnDown = _links[(i + 1) % _links.Count],
                selectOnLeft = row ? _links[i == footer ? _links.Count - 1 : i - 1] : null,
                selectOnRight = row ? _links[i == _links.Count - 1 ? footer : i + 1] : null
            };
        }
        var current = EventSystem.current?.currentSelectedGameObject;
        if (!_links.Any(item => item.gameObject == current)) {
            (_phase is RematchPhase.Fighting or RematchPhase.Loading ? _last.Selectable : _links[0]).Select();
        }
    }

    private void Primary() {
        if (_editing) {
            var plan = new RematchPlan(_mode, _route, _health, _damage);
            if (plan.Valid) _pending = () => _save.InviteRematch(plan);
        } else if (_phase == RematchPhase.Results && _save.QuickIsHost && _plan is { } repeat) {
            _pending = () => _save.InviteRematch(repeat);
        } else if (_phase == RematchPhase.Inviting && !_save.RematchReady) {
            _pending = _save.AcceptRematch;
        } else if (_phase is RematchPhase.Fighting or RematchPhase.Loading) {
            _pending = _save.ExitRematch;
        }
    }

    private void Back() {
        if (_phase == RematchPhase.Results && _editing) {
            _editing = false;
            _page = 0;
            Render();
        } else if (_phase is RematchPhase.Inviting or RematchPhase.Results) {
            _pending = _save.ExitRematch;
        } else {
            _pending = Close;
        }
    }

    internal void Open(MenuButton? entry) {
        if (IsOpen || InputHandler.Instance == null) return;
        _phase = _save.RematchState;
        _plan = _save.RematchPlan;
        if (_phase is RematchPhase.Inviting or RematchPhase.Results) {
            _hold = TimeManager.CreateTimeControl(0f, TimeManager.TimeControlInstance.Type.MinValue);
        }
        _entry = entry;
        _opened = Time.frameCount;
        _waitForRelease = true;
        _editing = false;
        _page = System.Math.Max(0, _save.RematchIndex) / PageSize;
        _previousMenu = PadNavigation.KeyboardMenu;
        if (InPause) {
            var screen = UIManager.instance.pauseMenuScreen.gameObject;
            _pause = screen.GetComponent<CanvasGroup>() ?? screen.AddComponent<CanvasGroup>();
            _enabled = _pause.interactable;
            _pause.interactable = false;
        } else {
            _input = InputHandler.Instance;
            _wasInputActive = _input.acceptingInput;
            _pauseAllowed = _input.PauseAllowed;
            _input.PreventPause();
            _input.StartUIInput();
            _hero = HeroController.SilentInstance;
            if (_hero != null) _hero.AddInputBlocker(this);
        }
        _cursor = Cursor.visible;
        Cursor.visible = true;
        PadNavigation.KeyboardMenu = _panel;
        _root.gameObject.SetActive(true);
        foreach (var text in _panel.GetComponentsInChildren<Text>(true)) text.font = Resources.FontManager.UIFontRegular;
        if (_fleur != null && _fleur.isActiveAndEnabled) _fleur.SetTrigger("show");
        Fit();
        if (_phase == RematchPhase.Idle) Edit(null);
        else Render();
        if (_first.Root.activeSelf && _first.Selectable.IsInteractable() &&
            _phase is RematchPhase.Inviting or RematchPhase.Results) _first.Selectable.Select();
    }

    private void Fit() {
        _panel.localScale = Vector3.one * Mathf.Min(1f, _root.rect.width / _panel.sizeDelta.x,
            _root.rect.height / _panel.sizeDelta.y);
    }

    internal void Tick() {
        if (!Current || _pause != null && !InPause || _input != null && UIManager.instance.uiState != UIState.PLAYING) {
            Close();
            return;
        }
        if (_hold != null && Time.timeScale > 0f) _hold.TimeScale = 0f;
        if (!Application.isFocused || Time.frameCount == _opened) {
            _waitForRelease = true;
            return;
        }
        var actions = InputHandler.Instance.inputActions;
        var held = actions.MenuSubmit.IsPressed || actions.MenuCancel.IsPressed || actions.Pause.IsPressed ||
                   Input.GetKey(KeyCode.Escape) || Input.GetMouseButton(0);
        if (_waitForRelease || _pending != null) {
            _waitForRelease = held;
            if (!held && _pending is { } action) {
                var resume = action != Close;
                Close();
                if (resume) {
                    PauseManager.ImmediateUnpauseIfPaused();
                    action();
                }
            }
            return;
        }
        if (actions.MenuCancel.WasPressed || actions.Pause.WasPressed || Input.GetKeyDown(KeyCode.Escape)) {
            Back();
            return;
        }
        if (_ready != _save.RematchReady || _count != _save.RematchCount || _total != _save.RematchTotal) Render();
        Fit();
        PadNavigation.KeepSelection(_panel);
    }

    internal void Close() {
        _hold?.Release();
        _hold = null;
        if (!IsOpen) return;
        _pending = null;
        _root.gameObject.SetActive(false);
        if (PadNavigation.KeyboardMenu == _panel) PadNavigation.KeyboardMenu = _previousMenu;
        _previousMenu = null;
        if (_hero != null) _hero.RemoveInputBlocker(this);
        _hero = null;
        if (_input != null) {
            if (_pauseAllowed) _input.AllowPause();
            if (!_wasInputActive && !CoopMessageBox.IsOpen) _input.StopUIInput();
            _input = null;
        }
        Cursor.visible = _cursor;
        if (_pause != null) _pause.interactable = _enabled;
        if (_entry != null && _entry.isActiveAndEnabled && InPause && !CoopMessageBox.IsOpen) _entry.Select();
        _entry = null;
        _pause = null;
        _plan = null;
        _choices = [];
        _route = [];
        _series.Clear();
    }
}
