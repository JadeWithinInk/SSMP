using System;
using GlobalEnums;
using SSMP.Game.Client;
using SSMP.Game.Client.Save;
using SSMP.Ui.Util;
using UnityEngine;
using UnityEngine.UI;
using static SSMP.Util.Lang;

namespace SSMP.Ui;

internal readonly struct BattleReportView(bool online, EncounterReport? report) {
    internal bool Visible { get; } = online;
    internal EncounterReport? Report { get; } = online ? report : null;
}

internal sealed class EncounterReportMenu {
    private const int PageSize = 2;
    private readonly RectTransform _root, _panel;
    private readonly Animator? _fleur;
    private readonly Text _title, _summary, _note, _pageNumber;
    private readonly PlayerStats[] _players = new PlayerStats[PageSize];
    private readonly NativeMenuAction _previous, _back, _next;
    private EncounterReport? _report;
    private CanvasGroup? _pause;
    private MenuButton? _entry;
    private int _page, _opened;
    private bool _closing, _enabled;

    internal bool IsOpen => _root.gameObject.activeSelf;
    private static bool InPause => UIManager.instance is { uiState: UIState.PAUSED, menuState: MainMenuState.PAUSE_MENU };

    internal EncounterReportMenu(Transform canvas) {
        _root = new GameObject("SSMP Encounter report", typeof(RectTransform)).GetComponent<RectTransform>();
        _root.SetParent(canvas, false);
        _root.anchorMin = Vector2.zero;
        _root.anchorMax = Vector2.one;
        _root.offsetMin = _root.offsetMax = Vector2.zero;
        _root.gameObject.SetActive(false);
        var layer = _root.gameObject.AddComponent<Canvas>();
        layer.overrideSorting = true;
        layer.sortingOrder = 30400;
        _root.gameObject.AddComponent<GraphicRaycaster>();
        _root.gameObject.AddComponent<Image>().color = new Color(.016f, .025f, .052f);
        _panel = new GameObject("Results", typeof(RectTransform)).GetComponent<RectTransform>();
        _panel.SetParent(_root, false);
        _panel.sizeDelta = new Vector2(1200, 960);
        _title = Label(_panel, "Outcome", 0, 338, 980, 54);
        _fleur = ConnectInterfaceHelpers.AddNativeFleur(_title.rectTransform, 35);
        _summary = Label(_panel, "Encounter", 0, 248, 1140, 30);
        _note = Label(_panel, "Notice", 0, -270, 1120, 25);
        _pageNumber = Label(_panel, "Page", 0, -315, 240, 23);
        for (var i = 0; i < PageSize; i++) _players[i] = new PlayerStats(_panel);
        _previous = Action("Previous", -360, () => ChangePage(-1));
        _back = Action("Back", 0, () => _closing = true);
        _next = Action("Next", 360, () => ChangePage(1));
    }

    private static Text Label(RectTransform parent, string name, int x, int y, int width, int size,
        TextAnchor alignment = TextAnchor.MiddleCenter) {
        var text = NativeMenuAction.CreateLabel(parent, name, "", size);
        var rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, size * 1.45f);
        text.alignment = alignment;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 15;
        text.resizeTextMaxSize = size;
        return text;
    }

    private sealed class PlayerStats {
        private readonly RectTransform _group;
        private readonly Text _name;
        private readonly (Text Label, Text Value)[] _stats = new (Text, Text)[8];

        internal PlayerStats(RectTransform panel) {
            _group = new GameObject("Player", typeof(RectTransform)).GetComponent<RectTransform>();
            _group.SetParent(panel, false);
            _group.sizeDelta = new Vector2(468, 436);
            _name = Label(_group, "Name", 0, 158, 464, 38);
            for (var i = 0; i < _stats.Length; i++) {
                var y = 93 - 42 * i;
                var label = Label(_group, "Stat", -103, y, 207, 28, TextAnchor.MiddleLeft);
                label.color = new Color(1, 1, 1, .76f);
                var value = Label(_group, "Value", 109, y, 195, 29, TextAnchor.MiddleRight);
                _stats[i] = (label, value);
            }
        }

        internal void Show(EncounterReportRow? row, bool complete, float x) {
            _group.gameObject.SetActive(row != null);
            if (row == null) return;
            _group.anchoredPosition = new Vector2(x, 0);
            var name = EncounterText.Name(row);
            _name.text = row.Local ? Pick($"{name} (you)", $"{name}（你）") : name;
            Set(0, "DPS", row.Dps.ToString("F1"));
            Set(1, Pick("Damage", "伤害"), row.Damage.ToString("N0"));
            Set(2, Pick("Share", "伤害占比"), complete ? $"{row.Share * 100:F1}%" : "—");
            Set(3, Pick("Hits taken", "受伤"), row.Hits.ToString());
            Set(4, Pick("Downs", "倒地"), row.Downs.ToString());
            Set(5, Pick("Assists", "救援"), row.Rescues.ToString());
            Set(6, Pick("Parries", "格挡"), row.Parries.ToString());
            Set(7, Pick("Guards", "守护"), row.Guards.ToString());

            void Set(int index, string label, string value) {
                _stats[index].Label.text = label;
                _stats[index].Value.text = row.Complete ? value : "—";
            }
        }
    }

    private NativeMenuAction Action(string name, int x, Action run) {
        var button = NativeMenuAction.Create(_panel, name, "", () => {
            if (!_closing && Time.frameCount != _opened) run();
        }, 34);
        var rect = (RectTransform) button.Root.transform;
        rect.anchoredPosition = new Vector2(x, -378);
        rect.sizeDelta = new Vector2(260, 62);
        return button;
    }

    internal void Open(MenuButton entry, EncounterReport? report) {
        if (IsOpen || !InPause) return;
        EncounterDps.LastRound?.SummaryTimer.Close();
        _entry = entry;
        var source = UIManager.instance.pauseMenuScreen.gameObject;
        _pause = source.GetComponent<CanvasGroup>() ?? source.AddComponent<CanvasGroup>();
        _enabled = _pause.interactable;
        _pause.interactable = false;
        _page = 0;
        _opened = Time.frameCount;
        _closing = false;
        _root.gameObject.SetActive(true);
        Fit();
        if (_fleur != null && _fleur.isActiveAndEnabled) _fleur.SetTrigger("show");
        PadNavigation.KeyboardMenu = _panel;
        _previous.SetText(Pick("Previous", "上一页"));
        _next.SetText(Pick("Next", "下一页"));
        _back.SetText(Pick("Back", "返回"));
        Render(report);
        _back.Selectable.Select();
    }

    private void ChangePage(int step) {
        if (_report == null) return;
        _page += step;
        Render(_report);
    }

    private void Render(EncounterReport? report) {
        _report = report;
        var count = report?.Rows.Count ?? 0;
        var pages = System.Math.Max(1, (count + PageSize - 1) / PageSize);
        _page = (_page + pages) % pages;
        _summary.rectTransform.anchoredPosition = new Vector2(0, report == null ? 40 : 248);
        _note.rectTransform.anchoredPosition = new Vector2(0, report == null ? -26 : -270);
        if (report == null) {
            _title.text = Pick("Last battle", "最近战报");
            _summary.text = Pick("No battles recorded yet", "本次联机暂无战报");
            _note.text = Pick("Results appear here after a victory or a wipe in a boss fight or arena.",
                "挑战首领或竞技场时，胜利或全员倒地后会在这里留下战报。");
        } else {
            var area = QuickSaveLocation.Area(report.Scene);
            _title.text = EncounterText.Outcome(report);
            _summary.text = $"{area}   ·   {EncounterText.Kind(report)}   ·   {EncounterText.Summary(report, false)}";
            _note.text = report.Complete ? "" : Pick("Incomplete records. Team totals and shares are hidden.",
                "部分队员的战斗记录不完整，已隐藏团队合计和伤害占比。");
            if (report.MutualRescue) {
                var friend = EncounterText.Name(report.Rows[1]);
                var you = report.Rows[0].Rescues;
                var them = report.Rows[1].Rescues;
                _note.text = Pick($"You helped {friend} ×{you} and they helped you ×{them}",
                    $"你帮 {friend} 破茧 {you} 次，{friend} 也救了你 {them} 次");
            }
        }

        _pageNumber.text = pages > 1 ? $"{_page + 1} / {pages}" : "";
        _next.Root.SetActive(pages > 1);
        _previous.Root.SetActive(pages > 1);
        var previous = pages > 1 ? _previous.Selectable : null;
        var next = pages > 1 ? _next.Selectable : null;
        Link(previous, next, _back.Selectable);
        Link(_back.Selectable, previous, next);
        Link(next, _back.Selectable, previous);
        var first = _page * PageSize;
        for (var i = 0; i < PageSize; i++) {
            var row = first + i < count ? report!.Rows[first + i] : null;
            _players[i].Show(row, report?.Complete == true, count - first == 1 ? 0 : i == 0 ? -280 : 280);
        }
    }

    private static void Link(Selectable? item, Selectable? left, Selectable? right) {
        if (item == null) return;
        item.navigation = new Navigation {
            mode = Navigation.Mode.Explicit, selectOnLeft = left, selectOnRight = right
        };
    }

    private void Fit() {
        _panel.localScale = Vector3.one * Mathf.Min(1f, _root.rect.width / _panel.sizeDelta.x,
            _root.rect.height / _panel.sizeDelta.y);
    }

    internal void Tick(EncounterReport? report) {
        if (!InPause) {
            Close();
            return;
        }
        if (Time.frameCount == _opened) return;
        var actions = InputHandler.Instance.inputActions;
        if (actions.MenuCancel.WasPressed || actions.Pause.WasPressed) _closing = true;
        if (_closing) {
            if (!actions.MenuCancel.IsPressed && !actions.MenuSubmit.IsPressed && !actions.Pause.IsPressed &&
                !Input.GetMouseButton(0)) {
                Close();
            }
            return;
        }
        if (_report != report) {
            if (_report?.Scene != report?.Scene || _report?.Id != report?.Id) _page = 0;
            Render(report);
        }
        Fit();
        PadNavigation.KeepSelection(_panel);
    }

    internal void Close() {
        if (!IsOpen) return;
        _root.gameObject.SetActive(false);
        PadNavigation.KeyboardMenu = null;
        if (_pause != null) _pause.interactable = _enabled;
        if (InPause && _entry != null && _entry.isActiveAndEnabled && _entry.IsInteractable()) _entry.Select();
        _entry = null;
        _pause = null;
        _report = null;
    }
}
