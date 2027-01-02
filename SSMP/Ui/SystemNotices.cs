using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace SSMP.Ui;

internal sealed class SystemNotices {
    private const float Lifetime = 8.5f;
    private const int Limit = 10;
    private readonly TextMeshProUGUI _text;
    private readonly Queue<(string Message, float Until)> _lines = new();
    internal float Height => _lines.Count == 0 ? 0f : Mathf.Min(_text.preferredHeight, 320f) + 8f;

    internal SystemNotices(Transform root) {
        _text = new GameObject("SSMP Notifications", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        var rect = _text.rectTransform;
        rect.SetParent(root, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        rect.anchoredPosition = new Vector2(25, 72);
        rect.sizeDelta = new Vector2(560, 320);
        Resources.FontManager.DrawInHudFont(_text);
        _text.fontSize = UiManager.SubTextFontSize;
        _text.alignment = TextAlignmentOptions.BottomLeft;
        _text.textWrappingMode = TextWrappingModes.Normal;
        _text.overflowMode = TextOverflowModes.Ellipsis;
        _text.richText = false;
        _text.parseCtrlCharacters = false;
        _text.raycastTarget = false;
        _text.color = new Color32(255, 170, 0, 255);
        _text.gameObject.SetActive(false);
    }

    internal void Show(string message) {
        if (string.IsNullOrWhiteSpace(message)) return;
        if (_lines.Count == Limit) _lines.Dequeue();
        _lines.Enqueue((message, Time.unscaledTime + Lifetime));
        Refresh();
    }

    internal void Tick() {
        if (_lines.Count == 0) return;
        var now = Time.unscaledTime;
        if (_lines.Peek().Until <= now) {
            while (_lines.Count != 0 && _lines.Peek().Until <= now) _lines.Dequeue();
            Refresh();
        }
        if (_lines.Count == 1) _text.alpha = Mathf.Clamp01(_lines.Peek().Until - now);
    }

    private void Refresh() {
        _text.gameObject.SetActive(_lines.Count > 0);
        _text.alpha = 1;
        do {
            _text.text = string.Join("\n", _lines.Select(line => line.Message));
            if (_lines.Count <= 1 || _text.preferredHeight <= _text.rectTransform.rect.height) return;
            _lines.Dequeue();
        } while (true);
    }
}
