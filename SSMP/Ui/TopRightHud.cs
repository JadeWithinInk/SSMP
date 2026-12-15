using GlobalEnums;
using SSMP.Game.Client;
using SSMP.Game.Settings;
using SSMP.Util;
using TMProOld;
using UnityEngine;

namespace SSMP.Ui;

internal sealed class TopRightHud(GameObject canvasRoot, ModSettings settings, UiManager ui) {
    private readonly Canvas _canvas = canvasRoot.GetComponent<Canvas>();
    private readonly SpeedrunTimerHud _timer = new(canvasRoot, settings);
    private readonly EncounterDpsHud _dps = new(canvasRoot);
    private readonly EncounterSummaryHud _summary = new(canvasRoot);

    internal void Tick() {
        var opacity = settings.ShowEncounterDps && EncounterDps.Active ? EncounterDps.Opacity : 0f;
        var recap = ui.TickReportShortcut();
        if ((!settings.ShowSpeedrunTimer && opacity <= 0f && recap == null) || HudGlobalHide.IsHidden ||
            GameManager.SilentInstance is not { profileID: > 0, GameState: GameState.PLAYING, IsInSceneTransition: false } game ||
            game.playerData is not { isInventoryOpen: false, permadeathMode: PermadeathModes.Off or PermadeathModes.On } ||
            UIManager.instance?.uiState != UIState.PLAYING ||
            GameCameras.SilentInstance is not { IsInCinematic: false, IsHudVisible: true, mainCamera: { } camera } ||
            camera == null || SceneUtil.IsNonGameplayScene(SceneUtil.GetCurrentSceneName())) {
            _timer.Hide();
            _dps.Hide();
            _summary.Hide();
            return;
        }

        var corner = Vector2.Min(camera.pixelRect.max, Screen.safeArea.max);
        var position = (corner - _canvas.pixelRect.max) / _canvas.scaleFactor + new Vector2(-32f, -32f);
        var timerHeight = _timer.Tick(game, position);
        var offset = timerHeight > 0f ? timerHeight + 16f : 0f;
        var bottom = Mathf.Max(camera.pixelRect.yMin, Screen.safeArea.yMin);
        var space = (corner.y - bottom) / _canvas.scaleFactor - 64f - offset;
        position.y -= offset;
        if (recap?.Report is { } report) _summary.Show(report, recap.Shortcut.Remaining, position, space);
        else _summary.Hide();
        if (opacity > 0f && EncounterDps.Rows.Count > 0) _dps.Show(EncounterDps.Rows, opacity, position, space);
        else _dps.Hide();
    }

    internal static TextMeshProUGUI CreateText(
        RectTransform parent, string name, string text, Vector2 position, Vector2 size, float fontSize
    ) {
        var rect = (RectTransform) new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        var value = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (Resources.FontManager.InGameNameFont != null) value.font = Resources.FontManager.PickInGameNameFont(text);
        rect.gameObject.AddComponent<CounterShadow>();
        value.richText = false;
        value.parseCtrlCharacters = false;
        value.fontSize = fontSize;
        value.color = Color.white;
        value.alignment = TextAlignmentOptions.Right;
        value.enableWordWrapping = false;
        value.OverflowMode = TextOverflowModes.Overflow;
        value.raycastTarget = false;
        value.text = text;
        return value;
    }

    private sealed class CounterShadow : MonoBehaviour {
        private Material? _shadowMaterial;

        private void Awake() {
            var digits = GetComponent<TextMeshProUGUI>();
            if (digits.fontSharedMaterial == null || !digits.fontSharedMaterial.HasProperty(ShaderUtilities.ID_UnderlayColor)) return;
            _shadowMaterial = digits.fontMaterial;
            _shadowMaterial.EnableKeyword(ShaderUtilities.Keyword_Underlay);
            _shadowMaterial.SetColor(ShaderUtilities.ID_UnderlayColor, new Color32(0, 0, 0, 200));
            _shadowMaterial.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -.35f);
            _shadowMaterial.SetFloat(ShaderUtilities.ID_UnderlayDilate, .18f);
            _shadowMaterial.SetFloat(ShaderUtilities.ID_UnderlaySoftness, .15f);
            digits.UpdateMeshPadding();
        }

        private void OnDestroy() {
            if (_shadowMaterial != null) Destroy(_shadowMaterial);
        }
    }
}
