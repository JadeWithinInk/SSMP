using System.Reflection;
using GlobalEnums;
using SSMP.Game.Settings;
using SSMP.Ui.Component;
using SSMP.Util;
using TMProOld;
using UnityEngine;
using UnityEngine.UI;

namespace SSMP.Ui;

internal sealed class SpeedrunTimerHud(GameObject canvasRoot, ModSettings settings) {
    private const float RowHeight = 32f;
    private static readonly FieldInfo? SessionPlayTimer =
        typeof(GameManager).GetField("sessionPlayTimer", BindingFlags.Instance | BindingFlags.NonPublic);
    private RectTransform? _panel;
    private (Text Label, TextMeshProUGUI Value) _elapsed, _target;
    private (SpeedrunTime Time, int TargetMinutes, bool SteelSoul, bool Chinese)? _shown;

    internal void Hide() {
        if (_panel != null && _panel.gameObject.activeSelf) _panel.gameObject.SetActive(false);
    }

    internal float Tick(GameManager game, Vector2 position) {
        var targetMinutes = settings.SpeedrunTargetMinutes;
        var playerData = game.playerData;
        if (!settings.ShowSpeedrunTimer ||
            !SpeedrunTime.TryRead(ReadPlayTime(game, playerData), targetMinutes, out var time)) {
            Hide();
            return 0f;
        }

        if (_panel == null) CreatePanel();
        if (_panel!.anchoredPosition != position) _panel.anchoredPosition = position;
        if (!_panel.gameObject.activeSelf) _panel.gameObject.SetActive(true);

        var steelSoul = playerData.permadeathMode == PermadeathModes.On;
        var chinese = Lang.IsChinese;
        if (_shown != (time, targetMinutes, steelSoul, chinese)) UpdateTime(time, targetMinutes, steelSoul, chinese);
        return _panel.sizeDelta.y;
    }

    private void UpdateTime(SpeedrunTime time, int targetMinutes, bool steelSoul, bool chinese) {
        if (_shown?.Chinese != chinese) {
            _elapsed.Label.font = _target.Label.font = Resources.FontManager.UIFontRegular;
        }
        _shown = (time, targetMinutes, steelSoul, chinese);
        _elapsed.Label.text = steelSoul
            ? (chinese ? "钢魂 · 已用" : "Steel Soul · IGT")
            : (chinese ? "普通 · 已用" : "Normal · IGT");
        _elapsed.Value.text = SpeedrunTime.Format(time.Elapsed);
        ShowTarget(SpeedrunTime.FormatTarget(targetMinutes), time.Remaining, chinese);
        var columnWidth = Mathf.Max(134f, Mathf.Max(_elapsed.Value.GetPreferredValues(_elapsed.Value.text).x,
            _target.Value.GetPreferredValues(_target.Value.text).x));
        var labelRight = -columnWidth - 12f;
        _elapsed.Label.rectTransform.anchoredPosition = new Vector2(labelRight, 0f);
        _target.Label.rectTransform.anchoredPosition = new Vector2(labelRight, -RowHeight);
    }

    private static float ReadPlayTime(GameManager game, PlayerData playerData) {
        // Quick loads can restore the saved time before the game updates its session baseline.
        return SessionPlayTimer?.GetValue(game) is float sessionTime
            ? playerData.playTime + sessionTime
            : game.PlayTime;
    }

    private void CreatePanel() {
        var panel = new GameObject("SSMP speedrun timer", typeof(RectTransform));
        _panel = (RectTransform) panel.transform;
        _panel.SetParent(canvasRoot.transform, false);
        _panel.SetAsFirstSibling();
        _panel.anchorMin = _panel.anchorMax = _panel.pivot = Vector2.one;
        _panel.sizeDelta = new Vector2(320f, 2f * RowHeight);
        _elapsed = CreateRow("Elapsed", 0f, 22f);
        _target = CreateRow("Goal", RowHeight, 26f);
        _shown = null;
    }

    private (Text Label, TextMeshProUGUI Value) CreateRow(string name, float top, float valueSize) {
        var label = WaitingRoomPanel.CreateLabel(_panel!, name + " label", "", Vector2.one, Vector2.one,
            new Vector2(190f, RowHeight), new Vector2(0f, -top), 19, Color.white, TextAnchor.MiddleRight);
        label.rectTransform.pivot = Vector2.one;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        var shadow = label.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color32(0, 0, 0, 200);
        shadow.effectDistance = new Vector2(1f, -1f);
        label.raycastTarget = false;
        var value = TopRightHud.CreateText(_panel!, name + " time", "", new Vector2(0f, -top),
            new Vector2(320f, RowHeight), valueSize);
        return (label, value);
    }

    private void ShowTarget(string target, long remaining, bool chinese) {
        var status = remaining switch {
            < 0 => chinese ? "超时" : "Over",
            0 => chinese ? "到时限" : "At limit",
            <= SpeedrunTime.WarningSeconds => chinese ? "即将到时" : "Almost up",
            _ => chinese ? "剩余" : "Left"
        };
        _target.Label.text = $"{target} · {status}";
        _target.Value.text = SpeedrunTime.Format(remaining);
    }
}
