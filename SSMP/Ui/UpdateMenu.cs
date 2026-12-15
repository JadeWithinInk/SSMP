using System;
using System.Collections.Generic;
using System.Linq;
using SSMP.Game.Settings;
using SSMP.Ui.Util;
using SSMP.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static SSMP.Util.Lang;

namespace SSMP.Ui;

internal enum UpdatePage { Notes, Notice, Installed, Conflict, Downloads }

internal sealed class UpdateMenu {
    private const float ViewHeight = 385f;
    private const string Releases = "https://github.com/JadeWithinInk/SSMP/releases";
    private const string Nexus = "https://www.nexusmods.com/hollowknightsilksong/mods/1482?tab=files";
    private static readonly Vector2 Center = new(.5f, .5f);
    private static readonly Color Subtle = new(.8f, .83f, .9f);
    private readonly RectTransform _root, _book;
    private readonly ModSettings _settings;
    private readonly ModUpdates _updates;
    private readonly Action _refreshLabel;
    private readonly Animator? _fleur;
    private readonly Text _title, _message, _status, _version, _date, _body;
    private readonly ScrollRect _scroll;
    private readonly List<NativeMenuAction> _versions = new(), _actions = new();
    private readonly Stack<UpdatePage> _history = new();
    private readonly NativeMenuAction _up, _down, _mute;
    private readonly RectTransform _mark;
    private readonly Action?[] _handlers = new Action?[4];
    private GameObject? _returnTo;
    private CanvasGroup? _source;
    private bool _interactable, _manual, _backPending;
    private int _frame, _index;
    private float _notesScale;
    private Transform? _previousMenu;
    private UpdatePage _page;
    private VersionConflict? _conflict;
    private List<ReleaseEntry> _entries = new();
    internal bool IsOpen => _root.gameObject.activeSelf;

    internal UpdateMenu(Transform parent, ModSettings settings, ModUpdates updates, Action refreshLabel) {
        _settings = settings;
        _updates = updates;
        _refreshLabel = refreshLabel;
        _root = Rect(parent, "SSMP Updates", 0, 0, 0, 0);
        _root.gameObject.SetActive(false);
        _root.anchorMin = Vector2.zero;
        _root.anchorMax = Vector2.one;
        var canvas = _root.gameObject.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 30001;
        _root.gameObject.AddComponent<GraphicRaycaster>();
        _root.gameObject.AddComponent<Image>().color = new Color(.016f, .025f, .052f, .955f);
        var heading = Rect(_root, "Heading", 0, 338, 900, 74);
        _title = NativeMenuAction.CreateLabel(heading, "Title", "", 54);
        _fleur = ConnectInterfaceHelpers.AddNativeFleur(heading, 35);
        _message = Label(_root, "Summary", 0, 50, 1010, 390, 31);
        _message.lineSpacing = 1.35f;
        _status = Label(_root, "Status", 0, -266, 1100, 64, 23);
        _status.color = Subtle;
        _book = Rect(_root, "Release history", 0, 0, 1120, 500);
        var line = new Color(1, 1, 1, .38f);
        CenteredMenuStyle.AddImage(_book, "Divider", new Vector2(-262, 0), new Vector2(1, 460), line);
        CenteredMenuStyle.AddImage(_book, "Underline", new Vector2(168, 182), new Vector2(774, 1), line);
        CenteredMenuStyle.AddImage(_root, "Footer", new Vector2(0, -327), new Vector2(740, 1), line);
        CenteredMenuStyle.AddDiamond(_root, "Silk", new Vector2(0, -327), 11, Color.white);
        _version = Label(_book, "Version", -38, 220, 360, 60, 37, TextAnchor.MiddleLeft);
        _date = Label(_book, "Date", 375, 220, 360, 60, 24, TextAnchor.MiddleRight);
        _date.color = Subtle;
        for (var i = 0; i < 5; i++) {
            var index = i;
            _versions.Add(Button(_book, "Version " + i, -405, 194 - 96 * i, 270, 30, () => SelectVersion(index)));
        }
        _mark = CenteredMenuStyle.AddDiamond(_book, "Selected release", Vector2.zero, 11, Color.white);
        var view = Rect(_book, "Changes", 168, -27, 774, ViewHeight);
        view.gameObject.AddComponent<Image>().color = Color.clear;
        view.gameObject.AddComponent<RectMask2D>();
        _scroll = view.gameObject.AddComponent<ScrollRect>();
        _scroll.viewport = view;
        _scroll.horizontal = false;
        _scroll.movementType = ScrollRect.MovementType.Clamped;
        _scroll.scrollSensitivity = 55;
        _body = Label(view, "Notes", 0, 0, 768, ViewHeight, 25, TextAnchor.UpperLeft);
        _body.font = Resources.FontManager.ChineseFont;
        _body.supportRichText = true;
        _body.lineSpacing = 1.18f;
        var content = _body.rectTransform;
        content.pivot = content.anchorMin = content.anchorMax = new Vector2(.5f, 1);
        content.anchoredPosition = Vector2.zero;
        _scroll.content = content;
        _up = Button(_book, "Read earlier", 600, 90, 70, 26, () => Scroll(1));
        _down = Button(_book, "Read further", 600, -135, 70, 26, () => Scroll(-1));
        _up.SetText("▲");
        _down.SetText("▼");
        _mute = Button(_root, "Skip release", 0, -188, 530, 25, ToggleSkip);
        for (var i = 0; i < _handlers.Length; i++) {
            var index = i;
            _actions.Add(Button(_root, "Action " + i, 0, 0, 310, 30, () => _handlers[index]?.Invoke()));
        }
    }

    private static RectTransform Rect(Transform parent, string name, float x, float y, float width, float height) {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        Place(rect, parent, x, y, width, height);
        return rect;
    }

    private static void Place(RectTransform rect, Transform parent, float x, float y, float width, float height) {
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = Center;
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x, y);
    }

    private Text Label(RectTransform parent, string name, int x, int y, int width, float height, int size,
        TextAnchor align = TextAnchor.MiddleCenter) {
        var text = Rect(parent, name, x, y, width, height).gameObject.AddComponent<Text>();
        text.font = _title.font;
        text.fontSize = size;
        text.supportRichText = false;
        text.raycastTarget = false;
        text.alignment = align;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    private NativeMenuAction Button(RectTransform parent, string name, int x, int y, int width, int size, Action press) {
        var button = NativeMenuAction.Create(parent, name, "", () => {
            if (!_backPending && Time.frameCount != _frame) press();
        }, size);
        Place((RectTransform) button.Root.transform, parent, x, y, width, 62);
        return button;
    }

    internal void Open(GameObject source, UpdatePage page, VersionConflict? conflict, bool manual) {
        _source = source.GetComponent<CanvasGroup>() ?? source.AddComponent<CanvasGroup>();
        _interactable = _source.interactable;
        _source.interactable = false;
        _returnTo = EventSystem.current?.currentSelectedGameObject;
        _previousMenu = PadNavigation.KeyboardMenu;
        PadNavigation.KeyboardMenu = _root;
        _history.Clear();
        _backPending = false;
        _index = 0;
        _manual = manual;
        _conflict = conflict;
        _entries = page == UpdatePage.Installed ? _updates.Installed : _updates.Entries;
        _root.gameObject.SetActive(true);
        if (_fleur != null && _fleur.isActiveAndEnabled) _fleur.SetTrigger("show");
        Show(page);
    }

    internal void Close() {
        if (!IsOpen) return;
        _root.gameObject.SetActive(false);
        PadNavigation.KeyboardMenu = _previousMenu;
        if (_source != null) _source.interactable = _interactable;
        if (_returnTo != null && _returnTo.activeInHierarchy) EventSystem.current?.SetSelectedGameObject(_returnTo);
        _returnTo = null;
        _source = null;
        _previousMenu = null;
    }

    internal void Tick() {
        if (_source == null || !_source.gameObject.activeInHierarchy) {
            Close();
            return;
        }
        if (Time.frameCount == _frame) return;
        var input = InputHandler.Instance.inputActions;
        if (input.MenuCancel.WasPressed || input.Pause.WasPressed || Input.GetKeyDown(KeyCode.Escape)) _backPending = true;
        if (_backPending) {
            if (input.MenuCancel.IsPressed || input.Pause.IsPressed || input.MenuSubmit.IsPressed ||
                Input.GetKey(KeyCode.Escape) || Input.GetMouseButton(0)) return;
            _backPending = false;
            if (_history.Count == 0) Close();
            else Show(_history.Pop());
            return;
        }
        PadNavigation.KeepSelection(_root);
        if (!_book.gameObject.activeSelf || _entries.Count == 0) return;
        if (_notesScale != _body.pixelsPerUnit) {
            ResizeNotes();
        }
        if (Input.GetKeyDown(KeyCode.PageUp)) Scroll(1);
        if (Input.GetKeyDown(KeyCode.PageDown)) Scroll(-1);
        var wheel = Input.mouseScrollDelta.y;
        if (wheel != 0 && _versions.Any(button => button.Root.activeSelf &&
            RectTransformUtility.RectangleContainsScreenPoint((RectTransform) button.Root.transform, Input.mousePosition))) {
            SelectVersion(Mathf.Clamp(_index - System.Math.Sign(wheel), 0, _entries.Count - 1));
            _versions[_index].Selectable.Select();
        }
    }

    private void Go(UpdatePage page) {
        _history.Push(_page);
        Show(page);
    }

    private void ActionAt(int i, string label, int x, int y, Action action) {
        var button = _actions[i];
        _handlers[i] = action;
        button.SetText(label);
        ((RectTransform) button.Root.transform).anchoredPosition = new Vector2(x, y);
        button.Root.SetActive(true);
    }

    private void Show(UpdatePage page) {
        _page = page;
        _frame = Time.frameCount;
        _book.gameObject.SetActive(page is UpdatePage.Notes or UpdatePage.Installed);
        _mute.Root.SetActive(page == UpdatePage.Notice);
        _message.gameObject.SetActive(!_book.gameObject.activeSelf);
        _message.rectTransform.anchoredPosition = new Vector2(0, 50);
        _message.font = page == UpdatePage.Notice ? Resources.FontManager.ChineseFont : Resources.FontManager.UIFontRegular;
        _message.text = _status.text = "";
        foreach (var action in _actions) action.Root.SetActive(false);
        var back = Pick("Back", "返回");
        var download = Pick("Download", "前往下载");
        switch (page) {
            case UpdatePage.Notes:
            case UpdatePage.Installed:
                _title.text = page == UpdatePage.Installed ? Pick("What's new", "本次更新") : Pick("Release notes", "更新日志");
                ActionAt(0, download, -184, -394, () => Go(UpdatePage.Downloads));
                ActionAt(1, back, 184, -394, Back);
                ShowNotes();
                break;
            case UpdatePage.Notice:
            case UpdatePage.Conflict:
                if (page == UpdatePage.Notice) {
                    _title.text = Pick("Update available", "发现新版本");
                    var latest = _entries[0];
                    _message.text = $"v{ModVersion.Short}   →   v{latest.Version}\n\n" + string.Join("\n", latest.Highlights());
                    _status.text = Pick("Update together before playing co-op.", "请和队友一起更新后再联机。");
                    RefreshSkip();
                    MarkSeen();
                } else {
                    _title.text = Pick("Different mod versions", "联机版本不一致");
                    var host = _conflict!.HostVersion ?? Pick("Unknown", "未知");
                    _message.text = Pick($"Host    {host}\nYou    {_conflict.LocalVersion}",
                        $"房主版本　{host}\n你的版本　{_conflict.LocalVersion}") + "\n\n" + ConflictAdvice(_conflict);
                }
                ActionAt(0, Pick("View details", "查看详情"), -360, -394, () => Go(UpdatePage.Notes));
                ActionAt(1, download, 0, -394, () => Go(UpdatePage.Downloads));
                ActionAt(2, page == UpdatePage.Notice ? Pick("Later", "稍后再说") : back, 360, -394, Back);
                break;
            case UpdatePage.Downloads:
                _title.text = Pick("Download options", "选择下载渠道");
                ShowDownloads();
                ActionAt(3, back, 0, -394, Back);
                break;
        }
        LinkButtons();
        var focus = _book.gameObject.activeSelf && _entries.Count > 0 ? _versions[_index] : _actions[0];
        EventSystem.current?.SetSelectedGameObject(focus.Selectable.gameObject);
    }

    private void Back() => _backPending = true;

    internal void Checked() {
        if (!IsOpen || _page == UpdatePage.Installed) return;
        if (_page == UpdatePage.Notes) {
            if (!_manual && _entries == _updates.Entries) {
                _status.text = "";
                return;
            }
            if (!_manual && _index > 0) {
                _status.text = Pick("Newer notes available. Reopen to view them.", "有新日志，重新打开即可查看。");
                return;
            }
            Show(UpdatePage.Notes);
        } else if (_page == UpdatePage.Downloads) {
            ShowDownloads();
        }
    }

    private void ShowNotes() {
        if (_page == UpdatePage.Notes) {
            if (_entries != _updates.Entries) _index = 0;
            _entries = _updates.Entries;
            if (_updates.Checking) _status.text = Pick("Checking for updates…", "正在检查更新……");
            else if (_manual && _updates.Failed) _status.text = Pick("Check failed. Showing saved notes.", "检查失败，暂时显示已有日志。");
            else if (_updates.Available) {
                _status.text = Pick($"Update available   v{_updates.Published}", $"发现新版本   v{_updates.Published}");
                MarkSeen();
            } else if (_manual && _updates.Published == ModVersion.Short) {
                _status.text = Pick("You're up to date.", "已是最新版本。");
            } else if (_manual) {
                _status.text = Pick("No newer release found.", "暂未发现更高版本。");
            }
        }
        for (var i = 0; i < _versions.Count; i++) {
            _versions[i].Root.SetActive(i < _entries.Count);
            if (i >= _entries.Count) continue;
            var version = _entries[i].Version;
            var suffix = version == ModVersion.Short ? Pick("Current", "当前")
                : version == _updates.Published ? Pick("Latest", "最新") : "";
            _versions[i].SetText($"v{version}   {suffix}".TrimEnd());
        }
        if (_entries.Count == 0) {
            _book.gameObject.SetActive(false);
            _message.gameObject.SetActive(true);
            _message.text = Pick("No release notes available.", "暂时没有可展示的日志。");
            return;
        }
        SelectVersion(_index);
    }

    private void SelectVersion(int index) {
        _index = index;
        for (var i = 0; i < _versions.Count; i++) _versions[i].SetColor(i == index ? Color.white : Subtle);
        _mark.anchoredPosition = new Vector2(-565, 194 - 96 * index);
        var entry = _entries[index];
        _version.text = "v" + entry.Version;
        _date.text = entry.Date.Replace('-', '.');
        var text = string.Join("\n\n", entry.Sections.Select(section =>
            (section.Title.Length == 0 ? "" : $"<size=29>✦ {section.Title}</size>\n") +
            "<color=#D6DBE7>" + string.Join("\n", section.Lines) + "</color>"));
        _body.text = ChineseLineBreaks.MarkFor(_body, text);
        _scroll.StopMovement();
        _scroll.content.anchoredPosition = Vector2.zero;
        ResizeNotes();
    }

    private void ResizeNotes() {
        _notesScale = _body.pixelsPerUnit;
        var height = Mathf.Max(ViewHeight, Mathf.Ceil(_body.preferredHeight) + 8);
        _scroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        var overflow = height > ViewHeight;
        _up.Root.SetActive(overflow);
        _down.Root.SetActive(overflow);
        LinkButtons();
    }

    private void Scroll(int direction) {
        var distance = _scroll.content.sizeDelta.y - ViewHeight;
        if (distance <= 0) return;
        _scroll.StopMovement();
        _scroll.verticalNormalizedPosition = Mathf.Clamp01(_scroll.verticalNormalizedPosition +
            direction * (ViewHeight - 54) / distance);
    }

    private void MarkSeen() {
        if (!_updates.Available || _settings.LastPromptedVersion == _updates.Published) return;
        _settings.LastPromptedVersion = _updates.Published!;
        _settings.Save();
    }

    private void ToggleSkip() {
        _settings.SkippedVersion = _settings.SkippedVersion == _updates.Published ? "" : _updates.Published!;
        _settings.Save();
        RefreshSkip();
        _refreshLabel();
    }

    private void RefreshSkip() {
        var symbol = _settings.SkippedVersion == _updates.Published ? "◆" : "◇";
        _mute.SetText(symbol + "  " + Pick("Skip this release", "不再提醒此版本"));
    }

    private void ShowDownloads() {
        var published = _updates.Published;
        var target = _conflict?.Difference == VersionDifference.LocalOlder ? _conflict.HostVersion : null;
        var version = target ?? published;
        var url = version == null ? Releases : $"{Releases}/tag/v{version}";
        _message.text = target != null ? Pick($"Host version   v{target}", $"房主版本   v{target}")
            : published == null ? Pick("Check the version before downloading", "下载前请核对版本号")
            : Pick($"GitHub release   v{published}", $"GitHub 正式版   v{published}");
        _message.rectTransform.anchoredPosition = new Vector2(0, 219);
        ActionAt(0, Pick("Heybox", "小黑盒"), 0, 109, () => {
            GUIUtility.systemCopyBuffer = "SSMP 共享存档联机（JadeWithinInk 分支）";
            _status.text = Pick("Name copied. Search Silksong mods in Heybox and verify the version.",
                "已复制模组名。在小黑盒的丝之歌模组工坊搜索 SSMP，选择 JadeWithinInk 分支并核对版本。");
        });
        ActionAt(1, "Nexus Mods", 0, 10, () => Application.OpenURL(Nexus));
        ActionAt(2, "GitHub Releases", 0, -89, () => Application.OpenURL(url));
        _status.text = Pick("Exit the game before installing. GitHub has the full package.\nNexus and Heybox require BepInEx 5. Check the version first.",
            "请退出游戏后再安装。GitHub 提供完整包。\n小黑盒和 Nexus 需已安装 BepInEx 5，同步可能延迟，请核对版本。");
    }

    internal static string ConflictAdvice(VersionConflict conflict) => conflict.Difference switch {
        VersionDifference.LocalOlder => Pick("Update to the host's version before joining.", "请更新到和房主相同的版本，再加入房间。"),
        VersionDifference.HostOlder => Pick("Ask the host to update to your version.", "你的版本较新，请房主更新后再联机。"),
        VersionDifference.DifferentBuild => Pick("Different builds. Install the same package.", "版本号相同，但构建不同。请全队安装同一份包。"),
        _ => Pick("Use the same package as the host.", "请与房主使用同一份安装包。")
    };

    private void LinkButtons() {
        var book = _book.gameObject.activeSelf;
        var first = _actions[0];
        var last = _actions.Last(button => button.Root.activeSelf);
        var vertical = _page == UpdatePage.Downloads;
        var above = book ? _versions[_index] : _mute.Root.activeSelf ? _mute : null;
        for (var i = 0; i < _actions.Count && _actions[i].Root.activeSelf; i++) {
            var before = i == 0 ? null : _actions[i - 1];
            var after = _actions[i] == last ? null : _actions[i + 1];
            if (vertical) Link(_actions[i], before, after);
            else Link(_actions[i], book && _down.Root.activeSelf && _actions[i] == last ? _down : above, null, before, after);
        }
        if (_mute.Root.activeSelf) Link(_mute, null, first);
        if (!book) return;
        for (var i = 0; i < _entries.Count; i++) {
            Link(_versions[i], i == 0 ? null : _versions[i - 1],
                i + 1 == _entries.Count ? first : _versions[i + 1], null, _up.Root.activeSelf ? _up : last);
        }
        Link(_up, null, _down, above);
        Link(_down, _up, last, above);
    }

    private static void Link(NativeMenuAction button, NativeMenuAction? up, NativeMenuAction? down,
        NativeMenuAction? left = null, NativeMenuAction? right = null) {
        button.Selectable.navigation = new Navigation {
            mode = Navigation.Mode.Explicit, selectOnUp = up?.Selectable, selectOnDown = down?.Selectable,
            selectOnLeft = left?.Selectable, selectOnRight = right?.Selectable
        };
    }
}
