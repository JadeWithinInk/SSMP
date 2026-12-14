using System;
using System.Globalization;
using GlobalEnums;
using SSMP.Game.Client;
using SSMP.Game.Client.Save;
using SSMP.Ui.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static SSMP.Util.Lang;

namespace SSMP.Ui;

internal sealed class EncounterReportMenu {
    private const int PageSize = 4;
    private static readonly int[] Columns = [-436, -252, -122, -2, 119, 235, 352, 474];
    private static readonly int[] Widths = [212, 124, 120, 108, 105, 105, 105, 114];
    private readonly RectTransform _root, _panel;
    private readonly Text _title, _summary, _note;
    private readonly Text[] _headers = new Text[Columns.Length];
    private readonly Text[,] _cells = new Text[PageSize, Columns.Length];
    private readonly Text[] _titles = new Text[PageSize];
    private readonly RectTransform[] _markers = new RectTransform[PageSize];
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
        _panel.sizeDelta = new Vector2(1260, 754);
        _panel.gameObject.AddComponent<Image>().color = new Color(.06f, .06f, .06f);
        _title = Label("Outcome", 0, 278, 1040, 48);
        _summary = Label("Encounter", 0, 217, 1040, 27);
        _note = Label("Notice", 0, -196, 1070, 22);
        for (var c = 0; c < Columns.Length; c++) {
            _headers[c] = Label("Heading", Columns[c], 150, Widths[c], 23);
            _headers[c].color = CenteredMenuStyle.Muted;
        }
        foreach (var y in new[] { 119, -166 }) {
            foreach (var x in new[] { -278, 278 })
                CenteredMenuStyle.AddImage(_panel, "Thread", new Vector2(x, y), new Vector2(534, 1), CenteredMenuStyle.Trim);
            CenteredMenuStyle.AddDiamond(_panel, "Knot", new Vector2(0, y), 9, CenteredMenuStyle.Ivory);
        }
        for (var i = 0; i < PageSize; i++) {
            var y = 92 - i * 70;
            _markers[i] = CenteredMenuStyle.AddDiamond(_panel, "You", new Vector2(-563, y), 9, Color.white);
            for (var c = 0; c < Columns.Length; c++) {
                _cells[i, c] = Label("Stat", Columns[c], y, Widths[c], 27);
            }
            _cells[i, 0].alignment = TextAnchor.MiddleLeft;
            _titles[i] = Label("Honours", 0, y - 30, 1084, 21);
            _titles[i].alignment = TextAnchor.MiddleLeft;
            _titles[i].color = CenteredMenuStyle.Ivory;
        }
        _previous = Action("Previous", -335, () => ChangePage(-1));
        _back = Action("Back", 0, () => _closing = true);
        _next = Action("Next", 335, () => ChangePage(1));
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
        rect.anchoredPosition = new Vector2(x, -265);
        rect.sizeDelta = new Vector2(244, 52);
        return button;
    }

    internal void Open(MenuButton entry) {
        if (IsOpen || !InPause || EncounterDps.LastReport is not { } report) return;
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
            Pick("Hits taken", "受伤"), Pick("Downs", "倒地"), Pick("Assists", "救援"), Pick("Parries", "格挡")];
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
        var kind = report.Arena ? Pick("Arena", "竞技场") : Pick("Boss", "首领战");
        var elapsed = TimeSpan.FromSeconds(report.Seconds);
        var time = $"{(int) elapsed.TotalMinutes:00}:{elapsed.Seconds:00}.{elapsed.Milliseconds / 100}";
        _title.text = report.Victory ? Pick("Victory", "胜利") : Pick("Defeat", "团灭");
        _summary.text = $"{area}   ·   {kind}   ·   {time}";
        _note.text = report.Complete ? "" : Pick("Some results are incomplete. Honours are withheld.",
            "部分队员的战斗记录不完整，本场暂不授予称号。");
        if (pages > 1) _note.text = $"{_page + 1} / {pages}    " + _note.text;
        _next.Root.SetActive(pages > 1);
        _previous.Root.SetActive(pages > 1);
        var back = _back.Selectable;
        var prev = _previous.Selectable;
        var next = _next.Selectable;
        back.navigation = new Navigation {
            mode = Navigation.Mode.Explicit, selectOnLeft = pages > 1 ? prev : null, selectOnRight = pages > 1 ? next : null
        };
        prev.navigation = next.navigation = new Navigation {
            mode = Navigation.Mode.Explicit, selectOnLeft = back, selectOnRight = back
        };
        for (var i = 0; i < PageSize; i++) {
            var index = _page * PageSize + i;
            var row = index < report.Rows.Count ? report.Rows[index] : null;
            _markers[i].gameObject.SetActive(row?.Local == true);
            _titles[i].text = row?.Titles ?? "";
            for (var c = 0; c < Columns.Length; c++) {
                _cells[i, c].text = row == null ? "" : Value(row, c);
            }
        }
    }

    private static string Value(EncounterReportRow row, int column) {
        if (column == 0) {
            var name = row.Name.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ')
                .Replace('\u2028', ' ').Replace('\u2029', ' ');
            return StringInfo.ParseCombiningCharacters(name).Length > 13
                ? new StringInfo(name).SubstringByTextElements(0, 12) + "…" : name;
        }
        if (!row.Complete) return "—";
        return column switch {
            1 => row.Damage.ToString(),
            2 => (row.Share * 100).ToString("F1") + "%",
            3 => row.Dps.ToString("F1"),
            4 => row.Hits.ToString(),
            5 => row.Downs.ToString(),
            6 => row.Rescues.ToString(),
            _ => row.Parries.ToString()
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
                !Input.GetMouseButton(0)) Close();
            return;
        }
        if (_report != report) Render(report);
        _panel.localScale = Vector3.one * Mathf.Min(1f, _root.rect.width / 1310f, _root.rect.height / 820f);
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
