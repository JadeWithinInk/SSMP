using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
    private readonly Text _title, _notice, _emailNotice, _preview, _status, _pageLabel, _logTimes;
    private readonly InputField _summary, _email;
    private readonly NativeMenuAction _previous, _includeButton, _next, _logsButton, _open, _copy, _export, _back, _manual;
    private CanvasGroup? _source;
    private GameObject? _returnTo;
    private Transform? _keyboardMenu;
    private BugReport? _report;
    private string[] _logs = [], _lines = [];
    private string? _session, _id, _pending;
    private CancellationTokenSource? _operation;
    private bool _wasInteractable, _closing, _include, _includeLogs, _styled;
    private int _issue;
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
        _panel.sizeDelta = new Vector2(1180, 900);
        _panel.gameObject.AddComponent<Image>().color = new Color(.06f, .06f, .06f);

        _title = Label("Title", 390, 60, 40);
        _notice = Label("Notice", 329, 62, 20);
        _notice.color = CenteredMenuStyle.Muted;
        _summary = CreateInput(265, 54, 24, BugReport.MaxDescriptionLength);
        _email = CreateInput(205, 48, 22, BugReportUpload.MaxEmailLength + 1);
        _emailNotice = Label("Email notice", 162, 32, 19);
        _emailNotice.color = CenteredMenuStyle.Muted;
        _preview = Label("Diagnostics", 8, 138, 21);
        _preview.supportRichText = false;
        _pageLabel = Label("Page", -78, 32, 19);
        _pageLabel.color = CenteredMenuStyle.Muted;
        _logTimes = Label("Sessions", -179, 36, 19);
        _logTimes.color = CenteredMenuStyle.Muted;
        _status = Label("Status", -376, 86, 19);
        _status.supportRichText = false;
        _status.color = CenteredMenuStyle.Muted;
        foreach (var y in new[] { 87, -101 }) {
            foreach (var x in new[] { -246, 246 }) {
                CenteredMenuStyle.AddImage(_panel, "Thread", new Vector2(x, y), new Vector2(470, 1), CenteredMenuStyle.Trim);
            }
            CenteredMenuStyle.AddDiamond(_panel, "Knot", new Vector2(0, y), 9, CenteredMenuStyle.Ivory);
        }

        _previous = AddButton("Previous", -360, 122, 220, 23, () => SetPage(_page - 1));
        _includeButton = AddButton("Include", 0, 122, 410, 25, ToggleDiagnostics);
        _next = AddButton("Next", 360, 122, 220, 23, () => SetPage(_page + 1));
        _logsButton = AddButton("Logs", 0, -136, 600, 25, ToggleLogs);
        _open = AddButton("Submit", 0, -236, 460, 34, () => StartReport(true));
        _copy = AddButton("Copy", -387, -303, 234, 22, CopyDiagnostics);
        _export = AddButton("Export", -128, -303, 218, 22, () => StartReport(false));
        _manual = AddButton("Draft", 142, -303, 224, 22, OpenDraft);
        _back = AddButton("Back", 389, -303, 170, 22, () => _closing = true);

        Navigate(_summary, down: _email);
        Navigate(_email, up: _summary, down: _includeButton.Selectable);
        Navigate(_previous.Selectable, right: _includeButton, up: _email, down: _logsButton.Selectable);
        Navigate(_next.Selectable, left: _includeButton, up: _email, down: _logsButton.Selectable);
        Navigate(_logsButton.Selectable, up: _includeButton.Selectable, down: _open.Selectable);
        Navigate(_open.Selectable, up: _logsButton.Selectable, down: _export.Selectable);
        Navigate(_copy.Selectable, right: _export, up: _open.Selectable);
        Navigate(_export.Selectable, left: _copy, right: _manual, up: _open.Selectable);
        Navigate(_manual.Selectable, left: _export, right: _back, up: _open.Selectable);
        Navigate(_back.Selectable, left: _manual, up: _open.Selectable);
        PadFocusFrame.Create(_root);
    }

    internal void Open(GameObject source, BugReport report, string? session) {
        if (IsOpen) return;
        _report = report;
        _session = session;
        _logs = SessionLogFiles.Recent(Path.Combine(BepInEx.Paths.BepInExRootPath, SessionLogFiles.FolderName),
            SessionLog.Current?.Path);
        _includeLogs = _logs.Length > 0;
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
            "GitHub shows your description, selected diagnostics and log count.\nRaw logs may include IDs, chat, IPs and paths. Maintainers only · Tokyo · 30 days.",
            "GitHub 公开描述、选中的诊断和日志份数，请勿填写隐私信息。\n原始日志可能含玩家标识、聊天、IP 和路径，仅维护者可见，在东京保存 30 天。"
        );
        _summary.SetTextWithoutNotify("");
        ((Text) _summary.placeholder).text = Lang.Pick(
            $"Describe what happened (up to {BugReport.MaxDescriptionLength} characters)",
            $"请描述遇到的问题和发生时间（最多 {BugReport.MaxDescriptionLength} 字）");
        _email.SetTextWithoutNotify("");
        ((Text) _email.placeholder).text = Lang.Pick("Contact email (optional)", "联系邮箱（选填）");
        _emailNotice.text = Lang.Pick(
            "Email stays private. Confirm to get replies and updates for 30 days after submission.",
            "邮箱不公开。通过邮件确认后，可收到提交后 30 天内的回复和处理进展。");
        _status.text = "";
        _previous.SetText(Lang.Pick("Previous", "上一页"));
        _next.SetText(Lang.Pick("Next", "下一页"));
        _manual.SetText(Lang.Pick("GitHub draft", "GitHub 草稿"));
        _copy.SetText(Lang.Pick("Copy diagnostics", "复制完整诊断"));
        _export.SetText(Lang.Pick("Export to file", "导出到本地"));
        _back.SetText(Lang.Pick("Back", "返回"));
        RefreshChoices();
        _root.SetActive(true);
        if (!_styled) _styled = DialoguePanel.TryStyle(_panel);
        FitPanel();
        _open.Selectable.Select();
        if (report.NeedsPrevious) LoadPrevious(report, _logs, SessionLog.Current?.Path);
    }

    private async void LoadPrevious(BugReport report, string[] logs, string? current) {
        var previous = await Task.Run(() => BugReportLog.Previous(logs, current, SceneUtil.IsNonGameplayScene));
        if (_report != report || _operation != null || _id != null || previous.Length == 0) return;
        report.AddPrevious(previous);
        if (!_include) return;
        _lines = report.Lines;
        SetPage(_page);
    }

    private void FitPanel() {
        var area = ((RectTransform) _root.transform).rect;
        _panel.localScale = Vector3.one * Mathf.Min(1f, Mathf.Min(area.width / 1240f, area.height / 960f));
    }

    internal void Tick() {
        if (Time.frameCount == _openedFrame) return;
        FitPanel();
        var actions = InputHandler.Instance.inputActions;
        if (_summary.isFocused || _email.isFocused || _endedEditFrame == Time.frameCount) {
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
        _operation?.Cancel();
        _operation = null;
        _summary.readOnly = _email.readOnly = false;
        _lines = _logs = [];
        _session = null;
        _summary.SetTextWithoutNotify("");
        _email.SetTextWithoutNotify("");
    }

    private InputField CreateInput(int y, int height, int fontSize, int limit) {
        var input = new InputComponent(new ComponentGroup(), Vector2.zero, new Vector2(ContentWidth, height), "", "",
            CenteredMenuStyle.InputSprites, Resources.FontManager.ChineseFont, fontSize, limit);
        var rect = (RectTransform) input.GameObject.transform;
        rect.SetParent(_panel, false);
        rect.anchorMin = rect.anchorMax = Centre;
        rect.anchoredPosition = new Vector2(0, y);
        var field = input.GameObject.GetComponent<InputField>();
        field.textComponent.supportRichText = false;
        field.onEndEdit.AddListener(_ => _endedEditFrame = Time.frameCount);
        input.SetOnChange(_ => ResetSubmission());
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
        Selectable? up = null, Selectable? down = null) {
        button.navigation = new Navigation {
            mode = Navigation.Mode.Explicit, selectOnLeft = left?.Selectable, selectOnRight = right?.Selectable,
            selectOnUp = up, selectOnDown = down
        };
    }

    private void ToggleDiagnostics() {
        if (_operation != null) return;
        _include = !_include;
        RefreshChoices();
    }

    private void ToggleLogs() {
        if (_operation != null || _logs.Length == 0) return;
        _includeLogs = !_includeLogs;
        RefreshChoices();
    }

    private void ResetSubmission() {
        _id = null;
        _pending = null;
        _issue = 0;
        _status.text = "";
        _open.SetText(Lang.Pick("Submit report", "提交反馈"));
    }

    private void RefreshChoices() {
        ResetSubmission();
        _lines = _include ? _report!.Lines : [];
        _includeButton.SetText(_include
            ? Lang.Pick("Public diagnostics: On", "公开诊断：开启")
            : Lang.Pick("Public diagnostics: Off", "公开诊断：关闭"));
        _logsButton.SetText(_includeLogs
            ? Lang.Pick($"Upload raw logs ({_logs.Length}): On", $"上传原始日志：开启（{_logs.Length} 份）")
            : Lang.Pick("Upload raw logs: Off", "上传原始日志：关闭"));
        var dates = string.Join("   ·   ", _logs.Select(SessionLogFiles.DisplayTime));
        _logTimes.text = _logs.Length == 0
            ? Lang.Pick("No session logs found.", "未找到启动日志。")
            : !_includeLogs ? Lang.Pick("No logs or room ID will be sent.", "不上传日志和房间编号。")
            : dates + (_session == null ? "" : Lang.Pick("   ·   Linked by room ID", "   ·   按本局随机编号关联"));
        SetPage(0);
    }

    private void SetPage(int page) {
        var pages = (_lines.Length + LinesPerPage - 1) / LinesPerPage;
        _previous.Root.SetActive(pages > 1);
        _next.Root.SetActive(pages > 1);
        Navigate(_includeButton.Selectable, pages > 1 ? _previous : null, pages > 1 ? _next : null, _email, _logsButton.Selectable);
        _preview.alignment = pages > 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
        if (pages == 0) {
            _preview.text = Lang.Pick("Public diagnostics are off.", "公开诊断已关闭。");
            _pageLabel.text = "";
            return;
        }
        _page = (page + pages) % pages;
        _preview.text = string.Join("\n", _lines.Skip(_page * LinesPerPage).Take(LinesPerPage));
        _pageLabel.text = Lang.Pick("Public diagnostics", "公开诊断预览") + $"   {_page + 1} / {pages}";
    }

    private void OpenDraft() {
        if (_report == null || _operation != null) return;
        var email = _email.text.Trim();
        if (email.Length > 0 && BugReportUpload.ValidEmail(email) &&
            _summary.text.IndexOf(email, StringComparison.OrdinalIgnoreCase) >= 0) {
            _status.text = Lang.Pick("Remove your email from the public description before opening GitHub.",
                "问题描述会公开，请先从描述中移除联系邮箱，再打开 GitHub 草稿。");
            _summary.Select();
            return;
        }
        var draft = _report.CreateDraft(Lang.IsChinese, _include, _summary.text);
        _status.text = Lang.Pick("Browser drafts include up to 40 characters and limited diagnostics. No logs or email.",
            "浏览器草稿最多带入前 40 字和部分诊断，不上传日志或联系邮箱。");
        Application.OpenURL(draft.Url);
    }

    private void CopyDiagnostics() {
        if (_report == null || _operation != null) return;
        GUIUtility.systemCopyBuffer = _report.Text;
        _status.text = Lang.Pick("Diagnostics copied.", "已复制诊断信息。");
    }

    private async void StartReport(bool submit) {
        if (_report == null || _operation != null) return;
        if (submit && _issue > 0) {
            Application.OpenURL($"https://github.com/JadeWithinInk/SSMP/issues/{_issue}");
            return;
        }
        if (submit && _pending != null) {
            GUIUtility.systemCopyBuffer = _pending;
            _status.text = Lang.Pick($"Reference copied. {_pending}", $"已复制回执号 {_pending}");
            return;
        }
        var description = _summary.text.Trim();
        if (submit && description.Length == 0) {
            _status.text = Lang.Pick("Please describe the problem first.", "请先填写问题描述。");
            _summary.Select();
            return;
        }
        var email = submit ? _email.text.Trim() : "";
        if (!BugReportUpload.ValidEmail(email)) {
            _status.text = Lang.Pick("Check your email address or leave it blank.", "请检查邮箱地址，或留空后提交。");
            _email.Select();
            return;
        }
        var folder = Path.Combine(Application.persistentDataPath, "ssmp", "bug-reports");
        var logs = _includeLogs ? _logs : Array.Empty<string>();
        var diagnostics = _report.Text;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        var token = operation.Token;
        _summary.readOnly = _email.readOnly = true;
        _status.text = Lang.Pick("Preparing report…", "正在整理反馈…");
        (string? Path, int Count) archive = default;
        try {
            if (logs.Length > 0) {
                _status.text = Lang.Pick("Compressing original logs…", "正在压缩原始日志…");
                archive = await Task.Run(() => {
                    SessionLog.Current?.Flush();
                    return BugReportArchive.Create(folder, logs, token);
                }, token);
                token.ThrowIfCancellationRequested();
            }
            var counts = Lang.Pick($"Logs: {archive.Count}/{logs.Length}", $"日志 {archive.Count}/{logs.Length} 份");
            if (!submit) {
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, $"SSMP-report-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.txt");
                File.WriteAllText(path, diagnostics);
                GUIUtility.systemCopyBuffer = archive.Path ?? path;
                _status.text = Lang.Pick($"Saved locally. Path copied. {counts}\n{folder}", $"已保存并复制路径，{counts}\n{folder}");
                return;
            }
            _id ??= Guid.NewGuid().ToString("N");
            _status.text = Lang.Pick("Submitting…   ", "正在提交…   ") + counts;
            var result = await BugReportUpload.Submit(_id, description, _include ? diagnostics : "", _session, archive, email, token);
            token.ThrowIfCancellationRequested();
            if (result.Issue < 0) {
                Failed(archive.Path, Lang.Pick("Too many reports. Please retry later.", "提交过于频繁，请稍后重试。"));
                return;
            }
            if (archive.Path != null) {
                try {
                    File.Delete(archive.Path);
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                }
            }
            _issue = result.Issue;
            if (_issue > 0) {
                _open.SetText(Lang.Pick($"View issue #{_issue}", $"查看反馈 #{_issue}"));
                _status.text = Lang.Pick($"Report submitted. Issue #{_issue}", $"反馈已提交，问题编号 #{_issue}");
            } else {
                _pending = result.Pending;
                _open.SetText(Lang.Pick("Copy reference", "复制回执号"));
                _status.text = Lang.Pick($"Received, waiting for GitHub. Reference {result.Pending}",
                    $"服务已收到，等待 GitHub 建单。回执号 {result.Pending}");
            }
            _status.text += "   ·   " + counts;
            if (email.Length > 0) {
                _status.text += result.EmailDeclined
                    ? Lang.Pick("\nEmail notifications unavailable. Keep the reference above.", "\n未能订阅邮件通知，请保留上方编号。")
                    : Lang.Pick("\nCheck your inbox after the issue is created and confirm within 48 hours.",
                        "\n请在建单后查收邮件，并在收到后 48 小时内确认订阅。");
            }
            if (archive.Count < logs.Length) {
                _status.text += Lang.Pick("\nSome logs were too large or unreadable.", "\n部分日志过大或无法读取，已跳过。");
            }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
        } catch (Exception) {
            if (!token.IsCancellationRequested) {
                if (submit) Failed(archive.Path, Lang.Pick("No confirmation. Retry with the same description.", "未确认提交结果，可用原描述重试。"));
                else _status.text = Lang.Pick("Export failed. You can still copy diagnostics.", "导出失败，仍可复制诊断。");
            }
        } finally {
            if (_operation == operation) {
                _operation = null;
                _summary.readOnly = _email.readOnly = false;
            }
        }
    }

    private void Failed(string? zip, string reason) {
        _open.SetText(Lang.Pick("Retry", "重试提交"));
        _status.text = reason;
        if (zip == null) return;
        GUIUtility.systemCopyBuffer = zip;
        _status.text += Lang.Pick("\nSaved ZIP path copied.", "\n日志 ZIP 已保留，路径已复制。");
    }
}
