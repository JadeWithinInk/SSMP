using System;
using GlobalEnums;
using SSMP.Game.Client;
using SSMP.Game.Client.Save;
using SSMP.Ui.Util;
using UnityEngine;
using UnityEngine.UI;
using static SSMP.Util.Lang;

namespace SSMP.Ui;

internal sealed class EncounterReportMenu {
    private const int PageSize = 4;
    private static readonly int[] Columns = [-442, -273, -154, -42, 70, 178, 285, 392, 499];
    private static readonly int[] Widths = [200, 118, 108, 102, 108, 98, 98, 98, 98];
    private readonly RectTransform _root, _panel;
    private readonly Text _title, _summary, _note;
    private readonly Text[] _headers = new Text[Columns.Length];
    private readonly Text[,] _cells = new Text[PageSize, Columns.Length];
    private readonly RectTransform[] _markers = new RectTransform[PageSize];
    private readonly RectTransform[] _shares = new RectTransform[PageSize];
    private readonly NativeMenuAction _previous, _back, _next;
    private EncounterReport? _report;
    private CanvasGroup? _pause;
    private MenuButton? _entry;
    private int _page, _opened;
    private bool _closing, _enabled, _styled;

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
        _root.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .92f);
        _panel = new GameObject("Results", typeof(RectTransform)).GetComponent<RectTransform>();
        _panel.SetParent(_root, false);
        _panel.sizeDelta = new Vector2(1260, 660);
        _panel.gameObject.AddComponent<Image>().color = new Color(.06f, .06f, .06f);
        _title = Label("Outcome", 0, 253, 1040, 48);
        _summary = Label("Encounter", 0, 196, 1100, 27);
        _note = Label("Notice", 0, 152, 1070, 22);
        for (var c = 0; c < Columns.Length; c++) {
            _headers[c] = Label("Heading", Columns[c], 110, Widths[c], 23);
            _headers[c].color = CenteredMenuStyle.Muted;
        }
        foreach (var y in new[] { 79, -185 }) {
            foreach (var x in new[] { -278, 278 })
                CenteredMenuStyle.AddImage(_panel, "Thread", new Vector2(x, y), new Vector2(534, 1), CenteredMenuStyle.Trim);
            CenteredMenuStyle.AddDiamond(_panel, "Knot", new Vector2(0, y), 9, CenteredMenuStyle.Ivory);
        }
        for (var i = 0; i < PageSize; i++) {
            var y = 48 - i * 66;
            var bar = CenteredMenuStyle.AddImage(_panel, "Share", new Vector2(Columns[2] - 46, y - 21),
                new Vector2(92, 2), CenteredMenuStyle.Trim).rectTransform;
            bar.pivot = new Vector2(0, .5f);
            _shares[i] = bar;
            _markers[i] = CenteredMenuStyle.AddDiamond(_panel, "You", new Vector2(-563, y), 9, Color.white);
            for (var c = 0; c < Columns.Length; c++) {
                _cells[i, c] = Label("Stat", Columns[c], y, Widths[c], 27);
            }
            _cells[i, 0].alignment = TextAnchor.MiddleLeft;
        }
        _previous = Action("Previous", -460, () => ChangePage(-1));
        _back = Action("Back", 0, () => _closing = true);
        _next = Action("Next", 460, () => ChangePage(1));
    }

    private Text Label(string name, int x, int y, int width, int size) {
        var text = NativeMenuAction.CreateLabel(_panel, name, "", size);
        var rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, size * 1.45f);
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 15;
        text.resizeTextMaxSize = size;
        return text;
    }

    private NativeMenuAction Action(string name, int x, Action run) {
        var button = NativeMenuAction.Create(_panel, name, "", () => {
            if (!_closing && Time.frameCount != _opened) run();
        }, 31);
        var rect = (RectTransform) button.Root.transform;
        rect.anchoredPosition = new Vector2(x, -248);
        rect.sizeDelta = new Vector2(244, 52);
        return button;
    }

    internal void Open(MenuButton entry) {
        if (IsOpen || !InPause || EncounterDps.LastReport is not { } report) return;
        EncounterDps.LastRound!.SummaryTimer.Close();
        _entry = entry;
        var source = UIManager.instance.pauseMenuScreen.gameObject;
        _pause = source.GetComponent<CanvasGroup>() ?? source.AddComponent<CanvasGroup>();
        _enabled = _pause.interactable;
        _pause.interactable = false;
        _page = 0;
        _opened = Time.frameCount;
        _closing = false;
        _root.gameObject.SetActive(true);
        if (!_styled) _styled = DialoguePanel.TryStyle(_panel);
        PadNavigation.KeyboardMenu = _panel;
        _previous.SetText(Pick("Previous", "上一页"));
        _next.SetText(Pick("Next", "下一页"));
        _back.SetText(Pick("Back", "返回"));
        string[] headings = [Pick("Player", "队员"), Pick("Damage", "伤害"), Pick("Share", "占比"), "DPS",
            Pick("Hits taken", "受伤"), Pick("Downs", "倒地"), Pick("Assists", "救援"), Pick("Parries", "格挡"),
            Pick("Guards", "守护")];
        for (var c = 0; c < headings.Length; c++) _headers[c].text = headings[c];
        Render(report);
        _back.Selectable.Select();
    }

    private void ChangePage(int step) {
        if (_report == null) return;
        _page += step;
        Render(_report);
    }

    private void Render(EncounterReport report) {
        _report = report;
        var pages = System.Math.Max(1, (report.Rows.Count + PageSize - 1) / PageSize);
        _page = (_page + pages) % pages;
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
        if (pages > 1) _note.text = $"{_page + 1} / {pages}    " + _note.text;
        _next.Root.SetActive(pages > 1);
        _previous.Root.SetActive(pages > 1);
        var previous = pages > 1 ? _previous.Selectable : null;
        var next = pages > 1 ? _next.Selectable : null;
        Link(previous, next, _back.Selectable);
        Link(_back.Selectable, previous, next);
        Link(next, _back.Selectable, previous);
        for (var i = 0; i < PageSize; i++) {
            var index = _page * PageSize + i;
            var row = index < report.Rows.Count ? report.Rows[index] : null;
            _shares[i].localScale = new Vector3((float) (row?.Share ?? 0), 1, 1);
            _markers[i].gameObject.SetActive(row?.Local == true);
            for (var c = 0; c < Columns.Length; c++) {
                _cells[i, c].text = row == null ? "" : c == 2 && !report.Complete ? "—" : Value(row, c);
            }
        }
    }

    private static void Link(Selectable? item, Selectable? left, Selectable? right) {
        if (item == null) return;
        item.navigation = new Navigation {
            mode = Navigation.Mode.Explicit, selectOnLeft = left, selectOnRight = right
        };
    }

    private static string Value(EncounterReportRow row, int column) {
        if (column == 0) return EncounterText.Name(row);
        if (!row.Complete) return "—";
        return column switch {
            1 => row.Damage.ToString(),
            2 => (row.Share * 100).ToString("F1") + "%",
            3 => row.Dps.ToString("F1"),
            4 => row.Hits.ToString(),
            5 => row.Downs.ToString(),
            6 => row.Rescues.ToString(),
            7 => row.Parries.ToString(),
            _ => row.Guards.ToString()
        };
    }

    internal void Tick() {
        if (!InPause || EncounterDps.LastReport is not { } report) {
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
        if (_report != report) Render(report);
        _panel.localScale = Vector3.one * Mathf.Min(1f, _root.rect.width / 1310f, _root.rect.height / 726f);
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
