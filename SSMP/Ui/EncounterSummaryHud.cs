using SSMP.Game.Client;
using SSMP.Util;
using TMProOld;
using UnityEngine;

namespace SSMP.Ui;

internal sealed class EncounterSummaryHud(GameObject canvas) {
    private const float Width = 450f;
    private RectTransform _panel = null!;
    private CanvasGroup _group = null!;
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
        _group.alpha = Mathf.SmoothStep(0, 1, remaining * 16f);
    }

    private void Create() {
        _panel = new GameObject("SSMP battle summary", typeof(RectTransform)).GetComponent<RectTransform>();
        _panel.SetParent(canvas.transform, false);
        _panel.SetAsFirstSibling();
        _panel.anchorMin = _panel.anchorMax = _panel.pivot = Vector2.one;
        _panel.sizeDelta = new Vector2(Width, 110);
        _group = _panel.gameObject.AddComponent<CanvasGroup>();
        _group.interactable = _group.blocksRaycasts = false;
        _title = Line("Outcome", Lang.Pick("Boss", "首领战"), 0, 30);
        _numbers = Line("Team", Lang.Pick("Team", "团队"), 38, 24);
        _damage = Line("Damage", Lang.Pick("Damage", "总伤害"), 70, 24);
        _numbers.color = _damage.color = new Color(1, 1, 1, .88f);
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
