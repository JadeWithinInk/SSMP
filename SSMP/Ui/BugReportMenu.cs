using System;
using System.IO;
using System.Linq;
using SSMP.Logging;
using SSMP.Ui.Component;
using SSMP.Ui.Util;
using SSMP.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SSMP.Ui;

internal sealed class BugReportMenu {
    private const int LinesPerPage = 4;
    private const int ContentWidth = 962;
    private static readonly Vector2 Centre = new(.5f, .5f);

    private readonly GameObject _root;
    private readonly RectTransform _panel;
    private readonly Text _title, _notice, _preview, _status, _pageLabel;
    private readonly InputField _summary;
    private readonly NativeMenuAction _previous, _includeButton, _next, _open, _copy, _export, _back;
    private CanvasGroup? _source;
    private GameObject? _returnTo;
    private Transform? _keyboardMenu;
    private BugReport? _report;
    private (string Url, string[] Lines, int Omitted) _draft;
    private bool _wasInteractable, _closing, _include, _styled;
    private int _page, _openedFrame, _endedEditFrame;

    internal bool IsOpen => _root.activeSelf;
    internal bool SourceVisible => _source != null && _source.gameObject.activeInHierarchy;
    internal static string ButtonText => Lang.Pick("Report a bug", "反馈 Bug");

    internal BugReportMenu(Transform canvasRoot) {
        _root = new GameObject("SSMP Bug report", typeof(RectTransform));
        var root = (RectTransform) _root.transform;
        root.SetParent(canvasRoot, false);
        root.anchorMin = root.offsetMin = root.offsetMax = Vector2.zero;
        root.anchorMax = Vector2.one;
        _root.SetActive(false);
        var canvas = _root.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 30001;
        _root.AddComponent<GraphicRaycaster>();
        _root.AddComponent<Image>().color = new Color(0, 0, 0, .92f);

        _panel = (RectTransform) new GameObject("Report panel", typeof(RectTransform)).transform;
        _panel.SetParent(root, false);
        _panel.anchorMin = _panel.anchorMax = Centre;
        _panel.sizeDelta = new Vector2(1180, 820);
        _panel.gameObject.AddComponent<Image>().color = new Color(.06f, .06f, .06f);

        _title = Label("Title", 330, 72, 44);
        _notice = Label("Notice", 272, 46, 22);
        _notice.color = CenteredMenuStyle.Muted;
        _summary = CreateSummary();
        _preview = Label("Diagnostics", 11, 162, 21);
        _pageLabel = Label("Page", -90, 35, 19);
        _pageLabel.color = CenteredMenuStyle.Muted;
        _status = Label("Status", -314, 76, 19);
        _status.color = CenteredMenuStyle.Muted;
        foreach (var y in new[] { 102, -122 }) {
            foreach (var x in new[] { -246, 246 }) {
                CenteredMenuStyle.AddImage(_panel, "Thread", new Vector2(x, y), new Vector2(470, 1), CenteredMenuStyle.Trim);
            }
            CenteredMenuStyle.AddDiamond(_panel, "Knot", new Vector2(0, y), 9, CenteredMenuStyle.Ivory);
        }

        _previous = AddButton("Previous", -360, 140, 220, 23, () => SetPage(_page - 1));
        _includeButton = AddButton("Include", 0, 140, 410, 26, ToggleDiagnostics);
        _next = AddButton("Next", 360, 140, 220, 23, () => SetPage(_page + 1));
        _open = AddButton("Open", 0, -171, 460, 34, OpenDraft);
        _copy = AddButton("Copy", -320, -242, 310, 24, CopyDiagnostics);
        _export = AddButton("Export", 320, -242, 310, 24, ExportDiagnostics);
        _back = AddButton("Back", 0, -242, 200, 24, () => _closing = true);

        Navigate(_summary, down: _includeButton);
        Navigate(_previous.Selectable, right: _includeButton, up: _summary, down: _open);
        Navigate(_next.Selectable, left: _includeButton, up: _summary, down: _open);
        Navigate(_open.Selectable, up: _includeButton.Selectable, down: _back);
        Navigate(_copy.Selectable, right: _back, up: _open.Selectable);
        Navigate(_back.Selectable, left: _copy, right: _export, up: _open.Selectable);
        Navigate(_export.Selectable, left: _back, up: _open.Selectable);
        PadFocusFrame.Create(_root);
    }

    internal void Open(GameObject source, BugReport report) {
        if (IsOpen) return;
        _report = report;
        _source = source.GetComponent<CanvasGroup>() ?? source.AddComponent<CanvasGroup>();
        _wasInteractable = _source.interactable;
        _source.interactable = false;
        _returnTo = EventSystem.current?.currentSelectedGameObject;
        _keyboardMenu = PadNavigation.KeyboardMenu;
        PadNavigation.KeyboardMenu = _root.transform;
        _openedFrame = Time.frameCount;
        _closing = false;
        _include = true;
        _title.text = ButtonText;
        _notice.text = Lang.Pick(
            "Leave out private details. Review and post your public issue on GitHub.",
            "请勿填写隐私信息。跳转到 GitHub 后，补充复现步骤并确认发布。"
        );
        _summary.SetTextWithoutNotify("");
        ((Text) _summary.placeholder).text = Lang.Pick(
            $"What went wrong? (optional, up to {BugReport.MaxSummaryLength} characters)",
            $"用一句话描述遇到的问题（选填，最多 {BugReport.MaxSummaryLength} 字）");
        _status.text = "";
        _previous.SetText(Lang.Pick("Previous", "上一页"));
        _next.SetText(Lang.Pick("Next", "下一页"));
        _open.SetText(Lang.Pick("Open GitHub", "前往 GitHub"));
        _copy.SetText(Lang.Pick("Copy full diagnostics", "复制完整诊断"));
        _export.SetText(Lang.Pick("Export to file", "导出到本地"));
        _back.SetText(Lang.Pick("Back", "返回"));
        RefreshDraft();
        _root.SetActive(true);
        if (!_styled) _styled = DialoguePanel.TryStyle(_panel);
        FitPanel();
        _open.Selectable.Select();
    }

    private void FitPanel() {
        var area = ((RectTransform) _root.transform).rect;
        _panel.localScale = Vector3.one * Mathf.Min(1f, Mathf.Min(area.width / 1240f, area.height / 880f));
    }

    internal void Tick() {
        if (Time.frameCount == _openedFrame) return;
        FitPanel();
        var actions = InputHandler.Instance.inputActions;
        if (_summary.isFocused || _endedEditFrame == Time.frameCount) {
            if (actions.MenuCancel.WasPressed && actions.MenuCancel.LastInputType == InControl.BindingSourceType.DeviceBindingSource) {
                PadNavigation.StopTyping();
            }
            return;
        }
        if (actions.MenuCancel.WasPressed || actions.Pause.WasPressed) _closing = true;
        if (_closing) {
            if (!actions.MenuCancel.IsPressed && !actions.Pause.IsPressed && !actions.MenuSubmit.IsPressed &&
                !Input.GetMouseButton(0)) Close();
            return;
        }
        PadNavigation.KeepSelection(_root.transform);
    }

    internal void Close() {
        if (!IsOpen) return;
        PadNavigation.KeyboardMenu = _keyboardMenu;
        _root.SetActive(false);
        if (_source != null) _source.interactable = _wasInteractable;
        if (_returnTo != null && _returnTo.activeInHierarchy) EventSystem.current?.SetSelectedGameObject(_returnTo);
        _source = null;
        _returnTo = null;
        _keyboardMenu = null;
        _report = null;
        _draft = default;
        _summary.SetTextWithoutNotify("");
    }

    private InputField CreateSummary() {
        var input = new InputComponent(new ComponentGroup(), Vector2.zero, new Vector2(ContentWidth, 54), "", "",
            CenteredMenuStyle.InputSprites, Resources.FontManager.ChineseFont, 24, BugReport.MaxSummaryLength);
        var rect = (RectTransform) input.GameObject.transform;
        rect.SetParent(_panel, false);
        rect.anchorMin = rect.anchorMax = Centre;
        rect.anchoredPosition = new Vector2(0, 208);
        var field = input.GameObject.GetComponent<InputField>();
        field.textComponent.supportRichText = false;
        field.onEndEdit.AddListener(_ => _endedEditFrame = Time.frameCount);
        input.SetOnChange(_ => RefreshDraft());
        return field;
    }

    private Text Label(string name, int y, int height, int size) {
        var label = NativeMenuAction.CreateLabel(_panel, name, "", size);
        var rect = label.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Centre;
        rect.anchoredPosition = new Vector2(0, y);
        rect.sizeDelta = new Vector2(ContentWidth, height);
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Truncate;
        label.resizeTextForBestFit = true;
        label.resizeTextMinSize = 15;
        label.resizeTextMaxSize = size;
        label.color = CenteredMenuStyle.Ivory;
        return label;
    }

    private NativeMenuAction AddButton(string name, int x, int y, int width, int size, Action action) {
        var button = NativeMenuAction.Create(_panel, name, "", () => {
            if (!_closing && Time.frameCount != _openedFrame) action();
        }, size);
        var rect = (RectTransform) button.Root.transform;
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, size + 20);
        return button;
    }

    private static void Navigate(Selectable button, NativeMenuAction? left = null, NativeMenuAction? right = null,
        Selectable? up = null, NativeMenuAction? down = null) {
        button.navigation = new Navigation {
            mode = Navigation.Mode.Explicit, selectOnLeft = left?.Selectable, selectOnRight = right?.Selectable,
            selectOnUp = up, selectOnDown = down?.Selectable
        };
    }

    private void ToggleDiagnostics() {
        _include = !_include;
        RefreshDraft();
    }

    private void RefreshDraft() {
        if (_report == null) return;
        _draft = _report.CreateDraft(Lang.IsChinese, _include, _summary.text);
        _includeButton.SetText(_include
            ? Lang.Pick("Include diagnostics: On", "附带诊断：开启")
            : Lang.Pick("Include diagnostics: Off", "附带诊断：关闭"));
        SetPage(0);
    }

    private void SetPage(int page) {
        var pages = (_draft.Lines.Length + LinesPerPage - 1) / LinesPerPage;
        _previous.Root.SetActive(pages > 1);
        _next.Root.SetActive(pages > 1);
        Navigate(_includeButton.Selectable, pages > 1 ? _previous : null, pages > 1 ? _next : null, _summary, _open);
        _preview.alignment = pages > 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
        if (pages == 0) {
            _preview.text = _include
                ? Lang.Pick("Diagnostics exceed the link limit. Copy them to GitHub manually.", "诊断超出链接长度限制，可复制后粘贴到 GitHub。")
                : Lang.Pick("Only the issue template and your description will be sent.", "仅带入问题描述和反馈模板。");
            _pageLabel.text = "";
            return;
        }
        _page = (page + pages) % pages;
        _preview.text = string.Join("\n", _draft.Lines.Skip(_page * LinesPerPage).Take(LinesPerPage));
        _pageLabel.text = Lang.Pick("Issue preview", "随附诊断预览") + $"   {_page + 1} / {pages}";
        if (_draft.Omitted > 0) {
            _pageLabel.text += Lang.Pick($"   ·   {_draft.Omitted} older entries omitted", $"   ·   已略去 {_draft.Omitted} 条较早记录");
        }
    }

    private void OpenDraft() {
        if (_report != null) Application.OpenURL(_draft.Url);
    }

    private void CopyDiagnostics() {
        if (_report == null) return;
        GUIUtility.systemCopyBuffer = _report.Text;
        _status.text = Lang.Pick("Diagnostics copied.", "已复制诊断信息。");
    }

    private void ExportDiagnostics() {
        if (_report == null) return;
        var folder = Path.Combine(Application.persistentDataPath, "ssmp", "bug-reports");
        var path = Path.Combine(folder, $"SSMP-report-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.txt");
        try {
            Directory.CreateDirectory(folder);
            File.WriteAllText(path, _report.Text);
            var withLog = false;
            if (SessionLog.Current is { } log) {
                try {
                    log.CopyTo(Path.ChangeExtension(path, null) + "-log.txt");
                    withLog = true;
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                }
            }

            GUIUtility.systemCopyBuffer = path;
            _status.text = withLog
                ? Lang.Pick($"Saved with this session's log and copied the path:\n{path}", $"已保存（附本次日志）并复制文件路径\n{path}")
                : Lang.Pick($"Saved and copied the path:\n{path}", $"已保存并复制文件路径\n{path}");
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            _status.text = Lang.Pick("Could not save the file. You can still copy the diagnostics.", "保存失败，可以复制诊断信息。");
        }
    }
}
