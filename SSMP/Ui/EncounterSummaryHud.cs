using SSMP.Game.Client;
using SSMP.Ui.Util;
using SSMP.Util;
using TMProOld;
using UnityEngine;
using UnityEngine.UI;

namespace SSMP.Ui;

internal sealed class EncounterSummaryHud(GameObject canvas) {
    private const float Width = 450f;
    private RectTransform _panel = null!, _remaining = null!;
    private TextMeshProUGUI _title = null!, _numbers = null!, _honour = null!, _feat = null!, _symbol = null!;
    private Image _key = null!;
    private EncounterReport? _report;
    private InControl.BindingSourceType? _device;

    internal void Hide() {
        if (_panel != null && _panel.gameObject.activeSelf) _panel.gameObject.SetActive(false);
    }

    internal void Show(EncounterReport report, float remaining, Vector2 position, float space) {
        if (_panel == null) Create();
        if (!_panel!.gameObject.activeSelf) _panel.gameObject.SetActive(true);
        if (_report != report) {
            _report = report;
            _device = null;
            _title.text = $"{EncounterText.Kind(report)} · {EncounterText.Outcome(report)}";
            _numbers.text = EncounterText.Summary(report, true);
            if (report.Highlight is { } row) {
                _honour.text = $"{EncounterText.Name(row)}  ·  {row.Titles}";
                _feat.text = EncounterText.Feat(row);
            } else {
                _honour.text = report.Complete ? Lang.Pick($"Damage {report.TotalDamage:N0}", $"总伤害 {report.TotalDamage:N0}")
                    : Lang.Pick("Incomplete records", "部分记录缺失");
                _feat.text = "";
            }
        }
        var input = InputHandler.Instance;
        if (_device != input.lastActiveController) {
            _device = input.lastActiveController;
            var skins = UIManager.instance.uiButtonSkins;
            var skin = skins != null ? skins.GetButtonSkinFor(input.inputActions.QuickMap) : null;
            _key.sprite = skin?.sprite;
            _key.enabled = _key.sprite != null;
            _symbol.text = _key.enabled ? skin!.symbol ?? "" : Lang.Pick("Map", "地图");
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
        _panel.sizeDelta = new Vector2(Width, 211);
        _title = Line("Outcome", Lang.Pick("Boss", "首领战"), 0, 32);
        _numbers = Line("Team", Lang.Pick("Team", "团队"), 39, 26);
        _honour = Line("Honour", Lang.Pick("Honour", "称号"), 83, 27);
        _honour.color = CenteredMenuStyle.Ivory;
        _feat = Line("Feat", Lang.Pick("Feat", "战斗"), 116, 23);
        var hint = Line("Report", Lang.Pick("View report", "查看战报"), 162, 26);
        var width = hint.GetPreferredValues(hint.text).x;
        _key = CenteredMenuStyle.AddImage(_panel, "Map", new Vector2(Width / 2 - width - 43, -76), new Vector2(70, 37), Color.white);
        _key.preserveAspect = true;
        _symbol = TopRightHud.CreateText(_key.rectTransform, "Binding", "", Vector2.zero, new Vector2(54, 29), 22);
        _symbol.alignment = TextAlignmentOptions.Center;
        _symbol.rectTransform.pivot = _symbol.rectTransform.anchorMin = _symbol.rectTransform.anchorMax = Vector2.one * .5f;
        _symbol.enableAutoSizing = true;
        _symbol.fontSizeMin = 12;
        _symbol.fontSizeMax = 22;
        Line("Tap", Lang.Pick("Tap", "轻按"), 162, 26).rectTransform.anchoredPosition = new Vector2(-width - 87, -162);
        _remaining = CenteredMenuStyle.AddImage(_panel, "Time", Vector2.zero, new Vector2(width + 150, 2),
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
