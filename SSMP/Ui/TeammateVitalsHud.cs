using System.Collections.Generic;
using System.Reflection;
using SSMP.Game.Client.Save;
using SSMP.Util;
using TMProOld;
using UnityEngine;
using UnityEngine.UI;

namespace SSMP.Ui;

internal sealed class TeammateVitalsHud {
    internal readonly record struct Entry(ushort Id, string Name, bool LocalRoom, TeammateVitals? Value,
        int Hits, int Needed, float AlertUntil);

    private const float Width = 318f;
    private const float Step = 48f;
    private const float StatsWidth = 180f;
    private readonly List<Row> _rows = [];
    private RectTransform _panel = null!;
    private Canvas _canvas = null!;
    private Sprite? _mask;
    private Sprite[] _threads = [];
    private bool _checkedProfile;

    internal void PrepareIcons() {
        if (_checkedProfile) return;
        _checkedProfile = true;
        ReadNativeIcons();
    }

    internal void Hide() {
        if (_panel != null && _panel.gameObject.activeSelf) _panel.gameObject.SetActive(false);
    }

    internal void Clear() {
        Hide();
        if (_panel != null) Object.Destroy(_panel.gameObject);
        _panel = null!;
        _rows.Clear();
    }

    internal void Show(GameObject parent, Camera camera, IReadOnlyList<Entry> players, float now) {
        if (players.Count == 0) {
            Hide();
            return;
        }
        if (_panel == null) {
            _rows.Clear();
            if (_mask == null || _threads.Length == 0 || _threads[0] == null) ReadNativeIcons();
            _canvas = parent.GetComponent<Canvas>();
            _panel = MakeRect(parent.transform, "SSMP teammate vitals");
            _panel.SetAsFirstSibling();
            var group = _panel.gameObject.AddComponent<CanvasGroup>();
            group.interactable = group.blocksRaycasts = false;
        }

        var low = Vector2.Max(camera.pixelRect.min, Screen.safeArea.min);
        var high = Vector2.Min(camera.pixelRect.max, Screen.safeArea.max);
        var size = (high - low) / _canvas.scaleFactor;
        var height = players.Count * Step;
        var scale = Mathf.Clamp01(Mathf.Min((size.x * .43f - 36f) / Width, (size.y - 370f) / height));
        var top = new Vector2(low.x - _canvas.pixelRect.xMin, high.y - _canvas.pixelRect.yMax) / _canvas.scaleFactor;
        var position = top + new Vector2(36f, -245f);
        if (_panel.anchoredPosition != position) _panel.anchoredPosition = position;
        if (_panel.sizeDelta.y != height) _panel.sizeDelta = new Vector2(Width, height);
        if (_panel.localScale.x != scale) _panel.localScale = Vector3.one * scale;
        for (var i = 0; i < players.Count; i++) {
            if (i == _rows.Count) _rows.Add(new Row(_panel, i));
            _rows[i].Show(players[i], _mask, _threads, now);
        }
        for (var i = players.Count; i < _rows.Count; i++) _rows[i].Hide();
        if (!_panel.gameObject.activeSelf) _panel.gameObject.SetActive(true);
    }

    private void ReadNativeIcons() {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var health = typeof(SaveProfileHealthBar).GetField("healthTemplate", flags);
        foreach (var bar in UnityEngine.Resources.FindObjectsOfTypeAll<SaveProfileHealthBar>()) {
            if (bar == null || health?.GetValue(bar) is not Image image || image == null || image.sprite == null) continue;
            _mask = image.sprite;
            break;
        }
        var silk = typeof(SaveProfileSilkBar).GetField("silkChunkVariants", flags);
        foreach (var bar in UnityEngine.Resources.FindObjectsOfTypeAll<SaveProfileSilkBar>()) {
            if (bar == null || silk?.GetValue(bar) is not Sprite[] { Length: > 0 } variants || variants[0] == null) continue;
            _threads = variants;
            break;
        }
    }

    private static RectTransform MakeRect(Transform parent, string name) {
        var rect = (RectTransform) new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.sizeDelta = new Vector2(Width, Step);
        return rect;
    }

    private sealed class Row {
        private readonly CanvasGroup _group;
        private readonly TextMeshProUGUI _name;
        private readonly TextMeshProUGUI _notice;
        private readonly List<Image> _masks = [];
        private readonly List<Image> _silk = [];
        private Entry? _shown;

        internal Row(RectTransform panel, int index) {
            var root = MakeRect(panel, "Teammate");
            root.anchoredPosition = new Vector2(0f, -Step * index);
            _group = root.gameObject.AddComponent<CanvasGroup>();
            _name = TopRightHud.CreateText(root, "Name", "", new Vector2(-StatsWidth - 12f, 0f),
                new Vector2(Width - StatsWidth - 12f, Step), 22f);
            _name.alignment = TextAlignmentOptions.Left;
            _name.OverflowMode = TextOverflowModes.Ellipsis;
            _notice = TopRightHud.CreateText(root, "State", Lang.Pick("Waiting", "等待同步"), Vector2.zero,
                new Vector2(StatsWidth, Step), 20f);
            _notice.alignment = TextAlignmentOptions.Left;
            _notice.enableAutoSizing = true;
            _notice.fontSizeMin = 14f;
            _notice.fontSizeMax = 20f;
            _notice.OverflowMode = TextOverflowModes.Ellipsis;
        }

        internal void Hide() {
            if (_group.gameObject.activeSelf) _group.gameObject.SetActive(false);
        }

        internal void Show(Entry entry, Sprite? mask, Sprite[] threads, float now) {
            if (!_group.gameObject.activeSelf) _group.gameObject.SetActive(true);
            var remaining = Mathf.Clamp01((entry.AlertUntil - now) / .8f);
            var alpha = (entry.LocalRoom ? 1f : .56f) * (1f - .42f * Mathf.Sin(remaining * Mathf.PI));
            if (_group.alpha != alpha) _group.alpha = alpha;
            if (entry == _shown) return;
            if (_shown?.Name != entry.Name) {
                var name = entry.Name.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ')
                    .Replace('\u2028', ' ').Replace('\u2029', ' ');
                if (Resources.FontManager.InGameNameFont != null) _name.font = Resources.FontManager.PickInGameNameFont(name);
                _name.text = name;
            }
            _shown = entry;
            _name.color = entry.Needed > 0 || entry.Value is { Low: true } ? new Color32(248, 210, 155, 255) : Color.white;
            if (entry.Needed > 0) {
                Notice(Lang.Pick("Rescue", "等待救援") + $"  {entry.Hits}/{entry.Needed}");
            } else if (entry.Value is not { } stats) {
                Notice(Lang.Pick("Waiting for sync", "等待同步"));
            } else if (mask == null || threads.Length == 0 || threads[0] == null ||
                       stats.MaxHealth + stats.Blue > 12 || stats.MaxSilk is 0 or > 24) {
                var extra = stats.Blue > 0 ? $" +{stats.Blue}" : "";
                Notice(Lang.Pick($"HP {stats.Health}/{stats.MaxHealth}{extra}   Silk {stats.Silk}",
                    $"生命 {stats.Health}/{stats.MaxHealth}{extra}   灵丝 {stats.Silk}"));
            } else {
                _notice.gameObject.SetActive(false);
                var masks = stats.MaxHealth + stats.Blue;
                var step = Mathf.Min(20f, StatsWidth / masks);
                for (var i = 0; i < masks; i++) {
                    var blue = i >= stats.MaxHealth;
                    Color tint = blue ? new Color32(112, 206, 255, 255) : Tint(i < stats.Health);
                    Icon(_masks, i, mask, step, 20f, 5f, tint);
                }
                HideAfter(_masks, masks);
                step = Mathf.Min(10f, StatsWidth / stats.MaxSilk);
                for (var i = 0; i < stats.MaxSilk; i++) {
                    Icon(_silk, i, threads[i % threads.Length], step, 13f, 27f, Tint(i < stats.Silk));
                }
                HideAfter(_silk, stats.MaxSilk);
            }
        }

        private static Color Tint(bool full) => full ? Color.white : new Color(1f, 1f, 1f, .28f);

        private void Notice(string text) {
            HideAfter(_masks, 0);
            HideAfter(_silk, 0);
            _notice.gameObject.SetActive(true);
            _notice.text = text;
        }

        private void Icon(List<Image> icons, int index, Sprite sprite, float step, float height, float top, Color color) {
            if (index == icons.Count) {
                var icon = MakeRect(_group.transform, "Segment").gameObject.AddComponent<Image>();
                icon.raycastTarget = false;
                icon.preserveAspect = true;
                icons.Add(icon);
            }
            var image = icons[index];
            if (!image.gameObject.activeSelf) image.gameObject.SetActive(true);
            image.sprite = sprite;
            image.color = color;
            image.rectTransform.anchoredPosition = new Vector2(Width - StatsWidth + index * step, -top);
            image.rectTransform.sizeDelta = new Vector2(step, height);
        }

        private static void HideAfter(List<Image> icons, int count) {
            for (var i = count; i < icons.Count; i++) {
                if (icons[i].gameObject.activeSelf) icons[i].gameObject.SetActive(false);
            }
        }
    }
}
