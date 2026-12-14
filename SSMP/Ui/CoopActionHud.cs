using TMProOld;
using UnityEngine;

namespace SSMP.Ui;

internal sealed class CoopActionHud {
    private TextMeshProUGUI? _label;
    private Canvas? _canvas;

    internal void Hide() {
        if (_label != null && _label.gameObject.activeSelf) _label.gameObject.SetActive(false);
    }

    internal void Show(GameObject target, string text) {
        var root = UiManager.UiGameObject;
        if (root == null || GameCameras.SilentInstance is not { IsHudVisible: true, mainCamera: { } camera }) {
            Hide();
            return;
        }
        var point = camera.WorldToScreenPoint(target.transform.position + Vector3.up * 2.3f);
        if (point.z <= 0 || !camera.pixelRect.Contains(point) || !Screen.safeArea.Contains(point)) {
            Hide();
            return;
        }
        if (_label == null || _canvas == null) {
            _canvas = root.GetComponent<Canvas>();
            _label = TopRightHud.CreateText((RectTransform) root.transform, "Co-op action", text, Vector2.zero,
                new Vector2(460f, 42f), 25f);
            _label.rectTransform.pivot = new Vector2(.5f, .5f);
            _label.alignment = TextAlignmentOptions.Center;
            _label.color = new Color32(248, 226, 186, 255);
        }
        if (_label.text != text) _label.text = text;
        _label.rectTransform.anchoredPosition = ((Vector2) point - _canvas.pixelRect.max) / _canvas.scaleFactor;
        if (!_label.gameObject.activeSelf) _label.gameObject.SetActive(true);
    }
}
