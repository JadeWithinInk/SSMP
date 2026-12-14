using System.Collections.Generic;
using System.Globalization;
using SSMP.Game.Client;
using SSMP.Ui.Util;
using SSMP.Util;
using TMProOld;
using UnityEngine;

namespace SSMP.Ui;

internal sealed class EncounterDpsHud(GameObject canvasRoot) {
    private const float Width = 264f;
    private const float TitleHeight = 30f;
    private const float RowHeight = 37f;
    private const float ValueWidth = 90f;
    private const float MarkerX = Width / 2f - ValueWidth - 10f;

    private readonly List<Row> _rows = [];
    private RectTransform _panel = null!;
    private CanvasGroup _group = null!;
    private TextMeshProUGUI _notice = null!;

    internal void Hide() {
        if (_panel != null && _panel.gameObject.activeSelf) _panel.gameObject.SetActive(false);
    }

    internal void Show(IReadOnlyList<(string Name, double Dps, bool Local)> players, float opacity, Vector2 position,
        float availableHeight) {
        if (_panel == null) CreatePanel();
        if (!_panel!.gameObject.activeSelf) _panel.gameObject.SetActive(true);
        if (_panel.anchoredPosition != position) _panel.anchoredPosition = position;
        if (_group.alpha != opacity) _group.alpha = opacity;

        var finished = EncounterDps.Current is { Running: false } && EncounterDps.LastReport != null;
        var rowsHeight = TitleHeight + RowHeight * players.Count;
        var height = rowsHeight + (finished ? TitleHeight : 0f);
        if (_notice.gameObject.activeSelf != finished) _notice.gameObject.SetActive(finished);
        if (finished) {
            _notice.rectTransform.anchoredPosition = new Vector2(0, -rowsHeight);
            _notice.text = Lang.Pick("Pause · Last battle", "暂停菜单 · 最近战报");
        }
        if (_panel.sizeDelta.y != height) _panel.sizeDelta = new Vector2(Width, height);
        var scale = Mathf.Clamp01(availableHeight / height);
        if (_panel.localScale.x != scale) _panel.localScale = Vector3.one * scale;

        for (var i = 0; i < players.Count; i++) {
            var (name, dps, local) = players[i];
            if (i == _rows.Count) {
                _rows.Add(new Row(_panel, i, name, local));
            } else if (_rows[i].Name != name || _rows[i].Local != local) {
                _rows[i].Root.SetActive(false);
                Object.Destroy(_rows[i].Root);
                _rows[i] = new Row(_panel, i, name, local);
            }

            _rows[i].Show(dps);
        }

        for (var i = players.Count; i < _rows.Count; i++) {
            if (_rows[i].Root.activeSelf) _rows[i].Root.SetActive(false);
        }
    }

    private void CreatePanel() {
        _rows.Clear();
        _panel = MakeRect(canvasRoot.transform, "SSMP encounter DPS", 0f, TitleHeight);
        _panel.SetAsFirstSibling();
        _group = _panel.gameObject.AddComponent<CanvasGroup>();
        _group.interactable = _group.blocksRaycasts = false;
        _notice = TopRightHud.CreateText(_panel, "Report", Lang.Pick("Pause · Last battle", "暂停菜单 · 最近战报"),
            Vector2.zero, new Vector2(Width, TitleHeight), 20f);

        var title = TopRightHud.CreateText(_panel, "Title", "DPS", Vector2.zero, new Vector2(Width, TitleHeight), 20f);
        var rect = title.rectTransform;
        var end = Width / 2f - title.GetPreferredValues(title.text).x - 12f;
        var edge = MarkerX - 6f;
        CenteredMenuStyle.AddImage(rect, "Thread", new Vector2((edge - Width / 2f) / 2f, 0f),
            new Vector2(edge + Width / 2f, 1f), Color.white);
        CenteredMenuStyle.AddDiamond(rect, "Knot", new Vector2(MarkerX, 0f), 8f, Color.white);
        var start = MarkerX + 6f;
        if (end > start) {
            CenteredMenuStyle.AddImage(rect, "Tail", new Vector2((start + end) / 2f, 0f),
                new Vector2(end - start, 1f), Color.white);
        }
    }

    private static RectTransform MakeRect(Transform parent, string name, float top, float height) {
        var rect = (RectTransform) new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
        rect.anchoredPosition = new Vector2(0f, -top);
        rect.sizeDelta = new Vector2(Width, height);
        return rect;
    }

    private sealed class Row {
        internal GameObject Root { get; }
        internal string Name { get; }
        internal bool Local { get; }

        private readonly TextMeshProUGUI _value;
        private double _shown = -1d;

        internal Row(RectTransform panel, int index, string name, bool local) {
            Name = name;
            Local = local;
            var rect = MakeRect(panel, "Player", TitleHeight + index * RowHeight, RowHeight);
            Root = rect.gameObject;
            var display = name.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ')
                .Replace('\u2028', ' ').Replace('\u2029', ' ');
            var label = TopRightHud.CreateText(rect, "Name", display, new Vector2(-ValueWidth - 24f, 0f),
                new Vector2(Width - ValueWidth - 24f, RowHeight), 22f);
            label.OverflowMode = TextOverflowModes.Ellipsis;
            var marker = CenteredMenuStyle.AddDiamond(rect, "Marker", new Vector2(MarkerX, 0f), 6f, Color.white);
            if (local) {
                CenteredMenuStyle.AddImage(marker, "Fill", Vector2.zero, marker.sizeDelta, Color.white);
            } else {
                label.color = new Color(1f, 1f, 1f, .86f);
            }

            _value = TopRightHud.CreateText(rect, "Average DPS", "", Vector2.zero,
                new Vector2(ValueWidth, RowHeight), 27f);
            _value.enableAutoSizing = true;
            _value.fontSizeMin = 16f;
            _value.fontSizeMax = 27f;
            _value.OverflowMode = TextOverflowModes.Ellipsis;
        }

        internal void Show(double dps) {
            if (!Root.activeSelf) Root.SetActive(true);
            var rounded = System.Math.Round(dps, 1);
            if (_shown == rounded) return;
            _shown = rounded;
            _value.text = rounded.ToString("F1", CultureInfo.InvariantCulture);
        }
    }
}
