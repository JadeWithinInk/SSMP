using SSMP.Ui.Component;
using UnityEngine;
using UnityEngine.UI;

namespace SSMP.Ui;

internal sealed class CoopActionHud {
    private Text? _label;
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
            _label = WaitingRoomPanel.CreateLabel(root.transform, "Co-op action", "", Vector2.one, Vector2.one,
                new Vector2(560f, 44f), Vector2.zero, 25, new Color32(248, 226, 186, 255), TextAnchor.MiddleCenter);
            _label.rectTransform.pivot = new Vector2(.5f, .5f);
            _label.supportRichText = false;
            _label.raycastTarget = false;
            _label.resizeTextForBestFit = true;
            _label.resizeTextMinSize = 16;
            _label.resizeTextMaxSize = 25;
            _label.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, .8f);
        }
        if (_label.font != Resources.FontManager.UIFontRegular) _label.font = Resources.FontManager.UIFontRegular;
        if (_label.text != text) _label.text = text;
        _label.rectTransform.anchoredPosition = ((Vector2) point - _canvas.pixelRect.max) / _canvas.scaleFactor;
        if (!_label.gameObject.activeSelf) _label.gameObject.SetActive(true);
    }
}
