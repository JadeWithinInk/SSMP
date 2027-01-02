using System.Collections.Generic;
using System.Text;
using SSMP.Ui.Util;
using TMPro;
using UnityEngine;

namespace SSMP.Ui.Chat;

internal sealed class ChatBox {
    private const int HistoryLimit = 100;
    private const float Lifetime = 8f;
    private readonly List<(string Line, float Until)> _history = new();
    private readonly TextMeshProUGUI _text;
    private int _offset;
    private bool _expanded;
    private float _nextExpiry;
    private float _bottom;

    internal ChatBox(Transform root) {
        _text = new GameObject("Room chat", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        var rect = _text.rectTransform;
        rect.SetParent(root, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        rect.sizeDelta = new Vector2(560, 420);
        Resources.FontManager.DrawInHudFont(_text);
        _text.fontSize = UiManager.SubTextFontSize;
        _text.alignment = TextAlignmentOptions.BottomLeft;
        _text.richText = false;
        _text.parseCtrlCharacters = false;
        _text.raycastTarget = false;
        _text.textWrappingMode = TextWrappingModes.Normal;
        _text.color = CenteredMenuStyle.Ivory;
        _text.gameObject.SetActive(false);
    }

    internal void Show(string sender, string text) {
        if (_history.Count == HistoryLimit) _history.RemoveAt(0);
        if (_offset > 0) _offset = Mathf.Min(_offset + 1, _history.Count);
        _history.Add(($"[{sender}]  {text}", Time.unscaledTime + Lifetime));
        Refresh();
    }

    internal void Clear() {
        _history.Clear();
        _offset = 0;
        _expanded = false;
        Refresh();
    }

    internal void Tick(bool expanded, float noticeHeight) {
        if (_history.Count == 0) return;
        var bottom = 72f + noticeHeight;
        if (_bottom != bottom) {
            _bottom = bottom;
            _text.rectTransform.anchoredPosition = new Vector2(25, bottom);
        }
        var scroll = expanded ? Input.mouseScrollDelta.y : 0f;
        var offset = expanded ? Mathf.Clamp(_offset + System.Math.Sign(scroll), 0, _history.Count - 1) : 0;
        if (_expanded != expanded || _offset != offset ||
            (!expanded && _text.gameObject.activeSelf && Time.unscaledTime >= _nextExpiry)) {
            _expanded = expanded;
            _offset = offset;
            Refresh();
        }
        if (!expanded && _text.gameObject.activeSelf && _nextExpiry == _history[^1].Until) {
            _text.alpha = Mathf.Clamp01(_nextExpiry - Time.unscaledTime);
        }
    }

    private void Refresh() {
        var end = _history.Count - _offset;
        var lines = new StringBuilder();
        _text.alpha = 1;
        for (var i = end - 1; i >= 0; i--) {
            var (line, until) = _history[i];
            if (!_expanded && (until <= Time.unscaledTime || end - i > 4)) break;
            if (lines.Length > 0) lines.Insert(0, '\n');
            lines.Insert(0, line);
            if (i < end - 1 && _text.GetPreferredValues(lines.ToString(), 560, Mathf.Infinity).y >
                (_expanded ? 420 : 155)) {
                lines.Remove(0, line.Length + 1);
                break;
            }
            _nextExpiry = until;
        }
        _text.text = lines.ToString();
        _text.gameObject.SetActive(lines.Length > 0);
        if (lines.Length > 0) _text.transform.SetAsLastSibling();
    }
}
