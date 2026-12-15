using System;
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
    private readonly Text _title, _summary, _note, _story;
    private readonly Text[] _headers = new Text[Columns.Length];
    private readonly Text[,] _cells = new Text[PageSize, Columns.Length];
    private readonly Text[] _titles = new Text[PageSize];
    private readonly RectTransform[] _markers = new RectTransform[PageSize];
    private readonly Button[] _players = new Button[PageSize];
    private readonly RectTransform[] _shares = new RectTransform[PageSize];
    private readonly NativeMenuAction _previous, _back, _next, _cheer;
    private readonly Action<string> _send;
    private EncounterReport? _report;
    private CanvasGroup? _pause;
    private MenuButton? _entry;
    private int _page, _opened, _selected;
    private bool _closing, _enabled, _styled, _quick;

    internal bool IsOpen => _root.gameObject.activeSelf;
    private static bool InPause => UIManager.instance is { uiState: UIState.PAUSED, menuState: MainMenuState.PAUSE_MENU };

    internal EncounterReportMenu(Transform canvas, Action<string> send) {
        _send = send;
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
        _title = Label("Outcome", 0, 296, 1040, 48);
        _summary = Label("Encounter", 0, 237, 1100, 27);
        _note = Label("Notice", 0, 192, 1070, 22);
        _story = Label("Highlight", 0, -207, 1084, 25);
        _story.color = CenteredMenuStyle.Ivory;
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
            var area = CenteredMenuStyle.AddImage(_panel, "Player", new Vector2(0, y - 8), new Vector2(1150, 68), Color.clear);
            area.raycastTarget = true;
            area.canvasRenderer.cullTransparentMesh = false;
            var player = _players[i] = area.gameObject.AddComponent<Button>();
            player.targetGraphic = area;
            player.transition = Selectable.Transition.None;
            var index = i;
            player.onClick.AddListener(() => SelectRow(index));
            var bar = CenteredMenuStyle.AddImage(_panel, "Share", new Vector2(Columns[2] - 46, y - 21),
                new Vector2(92, 2), CenteredMenuStyle.Trim).rectTransform;
            bar.pivot = new Vector2(0, .5f);
            _shares[i] = bar;
            _markers[i] = CenteredMenuStyle.AddDiamond(_panel, "You", new Vector2(-563, y), 9, Color.white);
            for (var c = 0; c < Columns.Length; c++) {
                _cells[i, c] = Label("Stat", Columns[c], y, Widths[c], 27);
            }
            _cells[i, 0].alignment = TextAnchor.MiddleLeft;
            _titles[i] = Label("Honours", -367, y - 28, 350, 20);
            _titles[i].alignment = TextAnchor.MiddleLeft;
            _titles[i].color = CenteredMenuStyle.Ivory;
        }
        _previous = Action("Previous", -460, () => ChangePage(-1));
        _back = Action("Back", 0, () => _closing = true);
        _next = Action("Next", 460, () => ChangePage(1));
        _cheer = Action("Cheer", -145, Cheer);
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
        rect.anchoredPosition = new Vector2(x, -282);
        rect.sizeDelta = new Vector2(244, 52);
        return button;
    }

    internal void Open(MenuButton entry, bool quick) {
        if (IsOpen || !InPause || EncounterDps.LastReport is not { } report) return;
        EncounterDps.LastRound!.Shortcut.Close();
        _quick = quick;
        _selected = 0;
        for (var i = 0; i < System.Math.Min(PageSize, report.Rows.Count); i++) {
            if (report.Highlight == report.Rows[i]) _selected = i;
        }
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
        _cheer.SetText(Pick("Cheer in chat", "聊天致意"));
        string[] headings = [Pick("Player", "队员"), Pick("Damage", "伤害"), Pick("Share", "占比"), "DPS",
            Pick("Hits taken", "受伤"), Pick("Downs", "倒地"), Pick("Assists", "救援"), Pick("Parries", "格挡")];
        for (var c = 0; c < headings.Length; c++) _headers[c].text = headings[c];
        Render(report);
        _back.Selectable.Select();
    }

    private void ChangePage(int step) {
        if (_report == null) return;
        _page += step;
        _selected = 0;
        Render(_report);
    }

    private void Render(EncounterReport report) {
        _report = report;
        var pages = System.Math.Max(1, (report.Rows.Count + PageSize - 1) / PageSize);
        _page = (_page + pages) % pages;
        var area = QuickSaveLocation.Area(report.Scene);
        _title.text = EncounterText.Outcome(report);
        _summary.text = $"{area}   ·   {EncounterText.Kind(report)}   ·   {EncounterText.Summary(report, false)}";
        _note.text = report.Complete ? "" : Pick("Some results are incomplete. Honours are withheld.",
            "部分队员的战斗记录不完整，本场暂不授予称号。");
        if (report.MutualRescue) {
            var friend = EncounterText.Name(report.Rows[1]);
            var you = report.Rows[0].Rescues;
            var them = report.Rows[1].Rescues;
            _note.text = Pick($"Helping each other   ·   You helped {friend} ×{you} and they helped you ×{them}",
                $"互为援手   ·   你帮 {friend} 破茧 {you} 次，{friend} 也救了你 {them} 次");
        }
        if (pages > 1) _note.text = $"{_page + 1} / {pages}    " + _note.text;
        _next.Root.SetActive(pages > 1);
        _previous.Root.SetActive(pages > 1);
        var back = _back.Selectable;
        var count = System.Math.Min(PageSize, report.Rows.Count - _page * PageSize);
        _selected = System.Math.Min(_selected, count - 1);
        for (var i = 0; i < PageSize; i++) {
            var index = _page * PageSize + i;
            var row = index < report.Rows.Count ? report.Rows[index] : null;
            var player = _players[i];
            player.gameObject.SetActive(row != null);
            if (row != null) {
                player.navigation = new Navigation {
                    mode = Navigation.Mode.Explicit, selectOnUp = i > 0 ? _players[i - 1] : back,
                    selectOnDown = i + 1 < count ? _players[i + 1] : back, selectOnRight = back
                };
            }
            _shares[i].localScale = new Vector3((float) (row?.Share ?? 0), 1, 1);
            _markers[i].gameObject.SetActive(row?.Local == true);
            _titles[i].text = row?.Titles ?? "";
            for (var c = 0; c < Columns.Length; c++) {
                _cells[i, c].text = row == null ? "" : c == 2 && !report.Complete ? "—" : Value(row, c);
            }
        }
        SelectRow(_selected);
    }

    private void SelectRow(int index) {
        if (_report == null || _closing) return;
        _selected = index;
        var row = _report.Rows[_page * PageSize + index];
        for (var i = 0; i < PageSize; i++)
            _players[i].image.color = i == index ? new Color(1, .92f, .8f, .09f) : Color.clear;
        var name = EncounterText.Name(row);
        var cheered = EncounterDps.LastRound?.Cheered;
        var show = !row.Local && row.Complete && cheered == null;
        _story.text = row.Complete ? $"{name}   ·   {EncounterText.Feat(row)}" : "";
        if (cheered != null) _story.text += Pick($"    ·    Cheered {cheered}", $"    ·    已向 {cheered} 致意");
        _cheer.Root.SetActive(show);
        ((RectTransform) _back.Root.transform).anchoredPosition = new Vector2(show ? 145 : 0, -282);
        var back = _back.Selectable;
        var prev = _previous.Root.activeSelf ? _previous.Selectable : null;
        var next = _next.Root.activeSelf ? _next.Selectable : null;
        var first = show ? _cheer.Selectable : back;
        void Link(Selectable? item, Selectable? left, Selectable? right) {
            if (item != null) item.navigation = new Navigation {
                mode = Navigation.Mode.Explicit, selectOnLeft = left, selectOnRight = right,
                selectOnUp = _players[index], selectOnDown = _players[0]
            };
        }
        Link(prev, next, first);
        if (show) Link(first, prev, back);
        Link(back, show ? first : prev, next);
        Link(next, back, prev);
    }

    private void Cheer() {
        if (_report == null || !InPause || !Application.isFocused || !_cheer.Root.activeInHierarchy) return;
        var row = _report.Rows[_page * PageSize + _selected];
        if (EncounterDps.LastRound?.TryCheer(row) != true) return;
        var name = EncounterText.Name(row);
        _send(Pick($"Cheers to {name}! Great fight!", $"向 {name} 致意，打得漂亮！"));
        _back.Selectable.Select();
        SelectRow(_selected);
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
                !Input.GetMouseButton(0)) {
                Close();
                if (_quick && InPause) UIManager.instance.TogglePauseGame();
            }
            return;
        }
        if (_report != report) Render(report);
        _panel.localScale = Vector3.one * Mathf.Min(1f, _root.rect.width / 1310f, _root.rect.height / 820f);
        PadNavigation.KeepSelection(_panel);
        var selected = EventSystem.current?.currentSelectedGameObject;
        for (var i = 0; i < PageSize; i++) {
            if (i != _selected && selected == _players[i].gameObject && _players[i].isActiveAndEnabled) SelectRow(i);
        }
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
