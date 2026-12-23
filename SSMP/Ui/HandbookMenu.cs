using System;
using GlobalEnums;
using SSMP.Game.Client.Save;
using SSMP.Game.Settings;
using SSMP.Ui.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static SSMP.Util.Lang;

namespace SSMP.Ui;

internal sealed class HandbookMenu {
    internal static string Title => Pick("Co-op guide", "联机手册");
    private static bool InPause => UIManager.instance is { uiState: UIState.PAUSED, menuState: MainMenuState.PAUSE_MENU };
    private readonly ModSettings _settings;
    private readonly RectTransform _root, _panel, _mark;
    private readonly Animator? _fleur;
    private readonly Text _title, _topic, _hint;
    private readonly (Text Name, Text Keys, Text Body)[] _rows = new (Text, Text, Text)[4];
    private readonly NativeMenuAction[] _chapters;
    private readonly NativeMenuAction _back;
    private readonly NativeMenuOption _device, _pages;
    private HandbookContent.Chapter[] _book;
    private CanvasGroup? _source;
    private GameObject? _entry;
    private Transform? _previousMenu;
    private int _chapter, _page, _opened;
    private bool _paused, _enabled, _closing;

    internal bool IsOpen => _root.gameObject.activeSelf;
    private bool AcceptingInput => IsOpen && !_closing && Time.frameCount != _opened;

    internal HandbookMenu(Transform canvas, ModSettings settings) {
        _settings = settings;
        _book = HandbookContent.Read(settings, false);
        _root = new GameObject("SSMP Handbook", typeof(RectTransform)).GetComponent<RectTransform>();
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
        _panel = new GameObject("Handbook", typeof(RectTransform)).GetComponent<RectTransform>();
        _panel.SetParent(_root, false);
        _panel.sizeDelta = new Vector2(1380, 960);

        _title = Label("Title", 0, 345, 1060, 80, 54, TextAnchor.MiddleCenter);
        _fleur = ConnectInterfaceHelpers.AddNativeFleur(_title.rectTransform, 35);
        var line = new Color(1, 1, 1, .38f);
        CenteredMenuStyle.AddImage(_panel, "Divider", new Vector2(-296, -8), new Vector2(1, 538), line);
        CenteredMenuStyle.AddImage(_panel, "Underline", new Vector2(174, 200), new Vector2(850, 1), line);
        CenteredMenuStyle.AddImage(_panel, "Footer", new Vector2(0, -352), new Vector2(960, 1), line);
        CenteredMenuStyle.AddDiamond(_panel, "Silk", new Vector2(0, -352), 11, Color.white);
        _mark = CenteredMenuStyle.AddDiamond(_panel, "Chapter", Vector2.zero, 11, Color.white);
        _topic = Label("Topic", 35, 238, 568, 60, 37);
        for (var i = 0; i < _rows.Length; i++) {
            var y = 163 - 116 * i;
            _rows[i] = (Label("Action", -61, y, 376, 42, 30),
                Label("Binding", 365, y, 468, 42, 26, TextAnchor.MiddleRight),
                Label("Description", 176, y - 56, 850, 70, 24, TextAnchor.UpperLeft));
            _rows[i].Keys.color = new Color(1f, .86f, .65f);
            _rows[i].Body.color = new Color(.83f, .85f, .91f);
            _rows[i].Body.supportRichText = true;
        }

        _device = NativeMenuOption.Create(_panel, "Input", Devices(), 0, index => Read(index == 1), 25);
        Place(_device.Root, 475, 238, 248, 52);
        _pages = NativeMenuOption.Create(_panel, "Page", PageNames(), 0, ShowPage, 27);
        Place(_pages.Root, 176, -313, 470, 54);
        _hint = Label("Navigation", -115, -403, 860, 58, 23, TextAnchor.MiddleCenter);
        _hint.color = CenteredMenuStyle.Muted;
        _back = NativeMenuAction.Create(_panel, "Back", "", () => {
            if (AcceptingInput) _closing = true;
        }, 30);
        Place(_back.Root, 447, -403, 250, 62);

        _chapters = new NativeMenuAction[_book.Length];
        for (var i = 0; i < _chapters.Length; i++) {
            var index = i;
            var button = NativeMenuAction.Create(_panel, "Chapter " + i, "", () => {
                if (!AcceptingInput) return;
                SelectChapter(index);
                _pages.Selectable.Select();
            }, 30);
            Place(button.Root, -466, ChapterY(i), 312, 66);
            _chapters[i] = button;
            var trigger = button.Selectable.GetComponent<EventTrigger>() ??
                          button.Selectable.gameObject.AddComponent<EventTrigger>();
            var select = new EventTrigger.Entry { eventID = EventTriggerType.Select };
            select.callback.AddListener(_ => SelectChapter(index));
            trigger.triggers.Add(select);
            var move = new EventTrigger.Entry { eventID = EventTriggerType.Move };
            move.callback.AddListener(data => {
                if (AcceptingInput && data is AxisEventData { moveDir: MoveDirection.Left or MoveDirection.Right } axis)
                    Turn(axis.moveDir == MoveDirection.Left ? -1 : 1);
            });
            trigger.triggers.Add(move);
        }
        for (var i = 0; i < _chapters.Length; i++) {
            Link(_chapters[i].Selectable, i == 0 ? _device.Selectable : _chapters[i - 1].Selectable,
                i == _chapters.Length - 1 ? _pages.Selectable : _chapters[i + 1].Selectable);
        }
        Link(_pages.Selectable, _device.Selectable, _back.Selectable);
    }

    private static void Link(Selectable item, Selectable up, Selectable down) {
        item.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnDown = down };
    }

    private static int ChapterY(int index) => 212 - index * 88;

    private static void Place(GameObject obj, int x, int y, int width, int height) {
        var rect = (RectTransform) obj.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private Text Label(string name, int x, int y, int width, int height, int size,
        TextAnchor align = TextAnchor.MiddleLeft) {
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

    private static string[] Devices() => [Pick("Keyboard", "键盘"), Pick("Gamepad", "手柄")];

    private string[] PageNames() {
        var pages = _book[_chapter].Pages;
        var names = new string[pages.Length];
        for (var i = 0; i < pages.Length; i++) names[i] = $"{pages[i].Name}     {i + 1} / {pages.Length}";
        return names;
    }

    private void Read(bool pad) {
        _book = HandbookContent.Read(_settings, pad);
        for (var i = 0; i < _chapters.Length; i++) _chapters[i].SetText(_book[i].Name);
        _pages.SetValues(PageNames());
        ShowPage(_page);
    }

    private void SelectChapter(int index) {
        if (_chapter == index) return;
        _chapter = index;
        _pages.SetValues(PageNames());
        ShowPage(0);
    }

    private void Turn(int delta) {
        var count = _book[_chapter].Pages.Length;
        ShowPage((_page + delta + count) % count);
    }

    private void ShowPage(int index) {
        _page = index;
        _pages.SetIndex(index);
        _mark.anchoredPosition = new Vector2(-635, ChapterY(_chapter));
        Link(_device.Selectable, _pages.Selectable, _chapters[_chapter].Selectable);
        Link(_back.Selectable, _pages.Selectable, _chapters[_chapter].Selectable);
        var page = _book[_chapter].Pages[index];
        _topic.text = page.Title;
        for (var i = 0; i < _rows.Length; i++) {
            var item = page.Entries[i];
            var (name, keys, body) = _rows[i];
            name.text = item.Name;
            keys.text = item.Keys;
            body.text = ChineseLineBreaks.MarkFor(body, item.Body);
        }
    }

    internal void Open(GameObject entry, GameObject source, bool paused) {
        if (IsOpen || paused && !InPause) return;
        _paused = paused;
        _entry = entry;
        _opened = Time.frameCount;
        _closing = false;
        var font = Resources.FontManager.UIFontRegular;
        foreach (var text in _panel.GetComponentsInChildren<Text>(true)) text.font = font;
        _title.text = Title;
        _back.SetText(Pick("Back", "返回"));
        _hint.text = Pick("Up / Down   Chapter       Left / Right   Page", "上下切换章节　　左右翻页");
        _device.SetValues(Devices());
        _device.SetIndex(InputHandler._controllerPressed ? 1 : 0);
        Read(InputHandler._controllerPressed);
        _source = source.GetComponent<CanvasGroup>() ?? source.AddComponent<CanvasGroup>();
        _enabled = _source.interactable;
        _source.interactable = false;
        _previousMenu = PadNavigation.KeyboardMenu;
        PadNavigation.KeyboardMenu = _panel;
        _root.gameObject.SetActive(true);
        Fit();
        if (_fleur != null && _fleur.isActiveAndEnabled) _fleur.SetTrigger("show");
        _chapters[_chapter].Selectable.Select();
    }

    private void Fit() {
        _panel.localScale = Vector3.one * Mathf.Min(1f, _root.rect.width / _panel.sizeDelta.x,
            _root.rect.height / _panel.sizeDelta.y);
    }

    internal void Tick(bool online) {
        if (_entry == null || !_entry.activeInHierarchy || _paused && (!online || !InPause) || CoopMessageBox.IsOpen) {
            Close();
            return;
        }
        if (Time.frameCount == _opened) return;
        var input = InputHandler.Instance.inputActions;
        if (input.MenuCancel.WasPressed || input.Pause.WasPressed || Input.GetKeyDown(KeyCode.Escape)) _closing = true;
        if (_closing) {
            if (!input.MenuCancel.IsPressed && !input.MenuSubmit.IsPressed && !input.Pause.IsPressed &&
                !Input.GetKey(KeyCode.Escape) && !Input.GetMouseButton(0)) Close();
            return;
        }
        Fit();
        PadNavigation.KeepSelection(_panel);
        var wheel = Input.mouseScrollDelta.y;
        if (Input.GetKeyDown(KeyCode.PageUp) || wheel > 0) Turn(-1);
        else if (Input.GetKeyDown(KeyCode.PageDown) || wheel < 0) Turn(1);
    }

    internal void Close() {
        if (!IsOpen) return;
        _root.gameObject.SetActive(false);
        PadNavigation.KeyboardMenu = _previousMenu;
        if (_source != null) _source.interactable = _enabled;
        if (_entry != null && _entry.activeInHierarchy && (!_paused || InPause) && !CoopMessageBox.IsOpen)
            _entry.GetComponentInChildren<Selectable>()?.Select();
        _entry = null;
        _source = null;
        _previousMenu = null;
    }
}
