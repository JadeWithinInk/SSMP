using System;
using System.Linq;
using System.Threading;
using SSMP.Ui.Util;
using SSMP.Util;
using UnityEngine;
using UnityEngine.UI;

namespace SSMP.Ui;

internal sealed partial class BugReportMenu {
    private readonly NativeMenuAction[] _rows = new NativeMenuAction[6];
    private RectTransform? _historyPanel;
    private Text _historyTitle = null!, _historyHint = null!, _historyStatus = null!;
    private NativeMenuAction _older = null!, _newer = null!, _refresh = null!, _clear = null!, _return = null!;
    private CancellationTokenSource? _refreshing;
    private int _historyPage;
    private bool _confirmClear;

    private void OpenHistory() {
        if (_operation != null) return;
        if (_confirmUpload) ResetButton();
        if (_historyPanel == null) {
            _historyPanel = new GameObject("My reports", typeof(RectTransform)).GetComponent<RectTransform>();
            _historyPanel.SetParent(_root.transform, false);
            _historyPanel.sizeDelta = _panel.sizeDelta;
            _historyPanel.gameObject.AddComponent<Image>().color = new Color(.06f, .06f, .06f);
            _historyTitle = Label("My reports", 375, 60, 38, _historyPanel);
            _historyHint = Label("Hint", 300, 72, 21, _historyPanel);
            _historyHint.color = CenteredMenuStyle.Muted;
            _historyStatus = Label("Status", -365, 72, 20, _historyPanel);
            _historyStatus.color = CenteredMenuStyle.Muted;
            for (var i = 0; i < _rows.Length; i++) {
                var row = i;
                _rows[i] = AddButton("Report", 0, 206 - 76 * i, 976, 22, () => ViewReport(row), _historyPanel);
            }
            _newer = AddButton("Previous", -401, -278, 150, 22, () => ShowPage(_historyPage - 1), _historyPanel);
            _older = AddButton("Next", -213, -278, 150, 22, () => ShowPage(_historyPage + 1), _historyPanel);
            _refresh = AddButton("Refresh", -20, -278, 150, 22, RefreshHistory, _historyPanel);
            _clear = AddButton("Clear", 205, -278, 220, 22, ClearHistory, _historyPanel);
            _return = AddButton("Back", 425, -278, 120, 22, CloseHistory, _historyPanel);
            DialoguePanel.TryStyle(_historyPanel);
        }
        _historyHint.text = Lang.Pick(
            "The last 50 reports on this device. Select a confirmed issue to open it on GitHub.\nRefresh checks recent issues. Unmatched drafts stay pending.",
            "本机保留最近 50 条反馈，选择已建单的记录可在 GitHub 查看。\n刷新会检查近期 Issue，未匹配的记录仍显示待确认。");
        _newer.SetText(Lang.Pick("Previous", "上一页"));
        _older.SetText(Lang.Pick("Next", "下一页"));
        _refresh.SetText(Lang.Pick("Refresh", "刷新"));
        _return.SetText(Lang.Pick("Back", "返回"));
        _panel.gameObject.SetActive(false);
        _historyPanel.gameObject.SetActive(true);
        FitPanel();
        ShowPage(0);
        (_history.Entries.Count > 0 ? _rows[0] : _return).Selectable.Select();
    }

    private void CloseHistory() {
        _refreshing?.Cancel();
        _refreshing = null;
        _historyPanel!.gameObject.SetActive(false);
        _panel.gameObject.SetActive(true);
        _myReports.Selectable.Select();
        _openedFrame = Time.frameCount;
    }

    private void ShowPage(int page) {
        var entries = _history.Entries;
        var pages = System.Math.Max(1, (entries.Count + _rows.Length - 1) / _rows.Length);
        _historyPage = (page + pages) % pages;
        _historyTitle.text = Lang.Pick("My reports", "我的反馈") + $"   {_historyPage + 1} / {pages}";
        _confirmClear = false;
        _clear.SetText(Lang.Pick("Clear local list", "清空本机记录"));
        _historyStatus.text = entries.Count == 0 ? Lang.Pick("No reports yet.", "暂无反馈记录。") : "";
        var start = _historyPage * _rows.Length;
        var count = System.Math.Min(_rows.Length, entries.Count - start);
        for (var i = 0; i < _rows.Length; i++) {
            var row = _rows[i];
            row.Root.SetActive(i < count);
            if (i >= count) continue;
            var entry = entries[start + i];
            var source = entry.GitHub ? "GitHub" : Lang.Pick("Quick", "快速反馈");
            var state = entry.Issue == 0 ? Lang.Pick("Pending", "待确认") : $"#{entry.Issue}" + (entry.Closed switch {
                true => Lang.Pick(" Closed", " 已关闭"),
                false => Lang.Pick(" Open", " 处理中"),
                null => ""
            });
            var title = new string(entry.Title.Where(c => !char.IsControl(c)).ToArray());
            if (title.Length > 22) title = title[..(char.IsHighSurrogate(title[21]) ? 21 : 22)] + "…";
            row.SetText($"{entry.CreatedUtc.ToLocalTime():MM-dd HH:mm}   ·   {source}   ·   {state}   ·   {title}");
            Navigate(row.Selectable, up: i > 0 ? _rows[i - 1].Selectable : null,
                down: i + 1 < count ? _rows[i + 1].Selectable : _refresh.Selectable);
        }
        _newer.Root.SetActive(pages > 1);
        _older.Root.SetActive(pages > 1);
        var up = count == 0 ? null : _rows[count - 1].Selectable;
        Navigate(_newer.Selectable, right: _older, up: up);
        Navigate(_older.Selectable, left: _newer, right: _refresh, up: up);
        Navigate(_refresh.Selectable, left: pages > 1 ? _older : null, right: _clear, up: up);
        Navigate(_clear.Selectable, left: _refresh, right: _return, up: up);
        Navigate(_return.Selectable, left: _clear, up: up);
    }

    private void ViewReport(int row) {
        var entry = _history.Entries[_historyPage * _rows.Length + row];
        ShowPage(_historyPage);
        if (entry.Issue > 0) Application.OpenURL($"https://github.com/JadeWithinInk/SSMP/issues/{entry.Issue}");
        else if (entry.GitHub) _historyStatus.text = Lang.Pick("Submit the draft in your browser, then refresh.",
            "请在浏览器中提交草稿，再刷新记录。");
        else {
            GUIUtility.systemCopyBuffer = entry.Reference;
            _historyStatus.text = Lang.Pick($"Reference copied. {entry.Reference}", $"已复制回执号 {entry.Reference}");
        }
    }

    private void ClearHistory() {
        if (_refreshing != null || _history.Entries.Count == 0) return;
        if (!_confirmClear) {
            _confirmClear = true;
            _clear.SetText(Lang.Pick("Confirm clear", "确认清空"));
            _historyStatus.text = Lang.Pick("Only this device's list will be cleared. Issues and Gists stay online.",
                "只清空本机记录，已发布的 Issue 和 Gist 不受影响。");
            return;
        }
        var cleared = _history.Clear();
        ShowPage(0);
        if (!cleared) _historyStatus.text = Lang.Pick("Could not clear local records.", "未能清空本机记录。");
    }

    private async void RefreshHistory() {
        if (_refreshing != null || _history.Entries.Count == 0) return;
        using var operation = new CancellationTokenSource();
        _refreshing = operation;
        ShowPage(_historyPage);
        _refresh.SetText(Lang.Pick("Refreshing…", "刷新中…"));
        try {
            var ok = await _history.RefreshAsync(operation.Token);
            if (operation.IsCancellationRequested) return;
            ShowPage(_historyPage);
            _historyStatus.text = ok ? Lang.Pick("Checked recent issues.", "已检查近期 Issue。")
                : Lang.Pick("Could not refresh. Showing saved records.", "刷新失败，已保留本机记录。");
        } catch (OperationCanceledException) when (operation.IsCancellationRequested) {
        } finally {
            if (_refreshing == operation) {
                _refreshing = null;
                _refresh.SetText(Lang.Pick("Refresh", "刷新"));
            }
        }
    }
}
