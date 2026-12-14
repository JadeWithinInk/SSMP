using System.Collections.Generic;
using SSMP.Ui.Resources;
using TMProOld;
using UnityEngine;
using UnityEngine.UI;
using Point = System.Numerics.Vector2;

namespace SSMP.Ui;

internal sealed class RescueGuideHud {
    private readonly RescueGuideLayout _layout = new();
    private readonly List<Guide> _guides = [];
    private readonly HashSet<ushort> _shown = [];
    private RectTransform _root = null!;
    private Canvas _canvas = null!;
    private Vector2 _center;
    private Point _frame;
    private int _used;

    internal bool Shows(ushort id) => _shown.Contains(id);

    internal void Hide() {
        _shown.Clear();
        if (_root != null && _root.gameObject.activeSelf) _root.gameObject.SetActive(false);
    }

    internal void Begin(Camera camera, GameObject canvasRoot) {
        if (_root == null) {
            _guides.Clear();
            _canvas = canvasRoot.GetComponent<Canvas>();
            _root = MakeRect("Rescue guides", canvasRoot.transform);
            _root.anchorMin = _root.anchorMax = Vector2.zero;
            _root.SetAsFirstSibling();
            var group = _root.gameObject.AddComponent<CanvasGroup>();
            group.interactable = group.blocksRaycasts = false;
        }

        _layout.Clear();
        _shown.Clear();
        _used = 0;
        var low = Vector2.Max(camera.pixelRect.min, Screen.safeArea.min);
        var high = Vector2.Min(camera.pixelRect.max, Screen.safeArea.max);
        _center = (low + high) * .5f;
        _root.anchoredPosition = (_center - _canvas.pixelRect.min) / _canvas.scaleFactor;
        var size = (high - low) / _canvas.scaleFactor;
        _frame = new Point(size.x, size.y);
    }

    internal void Show(ushort id, string name, int hits, int needed, Camera camera, GameObject cocoon) {
        var body = cocoon.GetComponentInChildren<Collider2D>();
        var center = body != null ? body.bounds.center : cocoon.transform.position + Vector3.up;
        var point = camera.WorldToScreenPoint(center);
        if (point.z <= 0) return;
        var outside = !camera.pixelRect.Contains(point) || !Screen.safeArea.Contains(point);
        if (outside && TextureManager.SilkNeedle == null) return;
        if (!outside) {
            point = camera.WorldToScreenPoint(center + Vector3.up * (body != null ? body.bounds.extents.y : 1f));
        }
        var relative = ((Vector2) point - _center) / _canvas.scaleFactor;
        if (!_layout.TryPlace(_frame, new Point(relative.x, relative.y), outside, out var label, out var needle)) return;
        if (_used == _guides.Count) _guides.Add(new Guide(_root));
        _guides[_used++].Show(name, hits, needed, label, needle, outside, relative);
        _shown.Add(id);
    }

    internal void End() {
        for (var i = _used; i < _guides.Count; i++) _guides[i].Hide();
        if (_root.gameObject.activeSelf != (_used > 0)) _root.gameObject.SetActive(_used > 0);
    }

    private static RectTransform MakeRect(string name, Transform parent) {
        var rect = (RectTransform) new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = Vector2.zero;
        return rect;
    }

    private sealed class Guide {
        private readonly RectTransform _label;
        private readonly Image _needle;
        private readonly TextMeshProUGUI _name;
        private readonly TextMeshProUGUI _count;
        private string? _player;
        private int _hits = -1;

        internal Guide(RectTransform root) {
            _label = MakeRect("Cocoon", root);
            _label.sizeDelta = new Vector2(RescueGuideLayout.LabelWidth, NeedleLayout.LabelHeight);
            _name = TopRightHud.CreateText(_label, "Name", "", new Vector2(-72f, 0f),
                new Vector2(RescueGuideLayout.LabelWidth - 72f, NeedleLayout.LabelHeight), 25f);
            _name.OverflowMode = TextOverflowModes.Ellipsis;
            _name.color = new Color32(248, 210, 155, 255);
            _count = TopRightHud.CreateText(_label, "Hits", "", Vector2.zero,
                new Vector2(72f, NeedleLayout.LabelHeight), 25f);
            _count.alignment = TextAlignmentOptions.Left;
            _needle = MakeRect("Rescue needle", _label).gameObject.AddComponent<Image>();
            _needle.rectTransform.sizeDelta = new Vector2(NeedleLayout.NeedleWidth, NeedleLayout.NeedleHeight);
            _needle.raycastTarget = false;
            _needle.preserveAspect = true;
        }

        internal void Show(string name, int hits, int needed, Point label, Point needle, bool outside, Vector2 direction) {
            if (!_label.gameObject.activeSelf) _label.gameObject.SetActive(true);
            _label.anchoredPosition = new Vector2(label.X, label.Y);
            var resize = _player != name || _hits != hits;
            if (_player != name) {
                _player = name;
                _name.text = name.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ')
                    .Replace('\u2028', ' ').Replace('\u2029', ' ');
                if (Resources.FontManager.InGameNameFont != null) {
                    _name.font = Resources.FontManager.PickInGameNameFont(_name.text);
                }
            }
            if (_hits != hits) {
                _hits = hits;
                _count.text = $" · {hits}/{needed}";
            }
            if (resize) {
                var nameWidth = Mathf.Min(_name.GetPreferredValues(_name.text).x, _name.rectTransform.sizeDelta.x);
                var countWidth = _count.GetPreferredValues(_count.text).x;
                var join = (nameWidth - countWidth - RescueGuideLayout.LabelWidth) * .5f;
                _name.rectTransform.anchoredPosition = new Vector2(join, 0f);
                _count.rectTransform.anchoredPosition = new Vector2(join + _count.rectTransform.sizeDelta.x, 0f);
            }
            if (_needle.enabled != outside) _needle.enabled = outside;
            if (!outside) return;
            _needle.sprite = TextureManager.SilkNeedle;
            _needle.rectTransform.anchoredPosition = new Vector2(needle.X - label.X, needle.Y - label.Y);
            _needle.rectTransform.localRotation = Quaternion.Euler(0f, 0f,
                Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 180f);
        }

        internal void Hide() {
            if (_label.gameObject.activeSelf) _label.gameObject.SetActive(false);
        }
    }
}
