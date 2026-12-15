using SSMP.Game.Client;
using SSMP.Ui.Util;
using SSMP.Util;
using TMProOld;
using UnityEngine;

namespace SSMP.Ui;

internal sealed class EncounterSummaryHud(GameObject canvas) {
    private const float Width = 450f;
    private RectTransform _panel = null!, _remaining = null!;
    private TextMeshProUGUI _title = null!, _numbers = null!, _damage = null!;
    private EncounterReport? _report;

    internal void Hide() {
        if (_panel != null && _panel.gameObject.activeSelf) _panel.gameObject.SetActive(false);
    }

    internal void Show(EncounterReport report, float remaining, Vector2 position, float space) {
        if (_panel == null) Create();
        if (!_panel!.gameObject.activeSelf) _panel.gameObject.SetActive(true);
        if (_report != report) {
            _report = report;
            _title.text = $"{EncounterText.Kind(report)} · {EncounterText.Outcome(report)}";
            _numbers.text = EncounterText.Summary(report, true);
            _damage.text = report.Complete ? EncounterText.Damage(report) : Lang.Pick("Incomplete records", "部分记录缺失");
        }
        _panel.anchoredPosition = position;
        _panel.localScale = Vector3.one * Mathf.Clamp01(space / _panel.sizeDelta.y);
        _remaining.localScale = new Vector3(remaining, 1f, 1f);
    }

    private void Create() {
        _panel = new GameObject("SSMP battle summary", typeof(RectTransform)).GetComponent<RectTransform>();
        _panel.SetParent(canvas.transform, false);
        _panel.SetAsFirstSibling();
        _panel.anchorMin = _panel.anchorMax = _panel.pivot = Vector2.one;
        _panel.sizeDelta = new Vector2(Width, 120);
        _title = Line("Outcome", Lang.Pick("Boss", "首领战"), 0, 32);
        _numbers = Line("Team", Lang.Pick("Team", "团队"), 39, 26);
        _damage = Line("Damage", Lang.Pick("Damage", "总伤害"), 73, 26);
        _damage.color = CenteredMenuStyle.Ivory;
        _remaining = CenteredMenuStyle.AddImage(_panel, "Time", Vector2.zero, new Vector2(264, 2),
            CenteredMenuStyle.Ivory).rectTransform;
        _remaining.anchorMin = _remaining.anchorMax = _remaining.pivot = Vector2.right;
        _remaining.anchoredPosition = Vector2.zero;
    }

    private TextMeshProUGUI Line(string name, string text, int top, int size) {
        var label = TopRightHud.CreateText(_panel, name, text, new Vector2(0, -top), new Vector2(Width, 40), size);
        label.enableAutoSizing = true;
        label.fontSizeMin = 18;
        label.fontSizeMax = size;
        label.OverflowMode = TextOverflowModes.Ellipsis;
        return label;
    }
}
