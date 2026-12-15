using System;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using InControl;
using SSMP.Game.Client.Save;
using SSMP.Game.Settings;
using SSMP.Networking.Client;
using SSMP.Ui.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static SSMP.Util.Lang;

namespace SSMP.Ui;

internal sealed class GiftInterface {
    private enum Page { Closed, Peers, Amount, Confirm, Guidance }

    private readonly UiManager _ui;
    private readonly CoopSave _save;
    private readonly NetClient _net;
    private readonly ModSettings _settings;
    private readonly GameObject _shade;
    private readonly Text _notice, _title, _body, _amount, _message;
    private readonly RectTransform _panel, _selection;
    private bool _hasDialogueSkin;
    private readonly List<(Button Button, Text Label)> _buttons = [];
    private readonly List<(string Label, Action Press, bool Enabled)> _choices = [];
    private readonly List<EventSystem> _navigation = [];
    private HeroActions? _heroActions;
    private GameObject? _lastSelection;
    private bool _heroEnabled, _keysEnabled, _cursorVisible;
    private bool _closing, _waitingForRelease;
    private int _focus, _value, _openedFrame, _lastActionFrame;
    private int _guidePage;
    private float _nextRefresh, _toastUntil;
    private string _peer = "", _error = "", _toast = "";
    private Page _page;
    internal bool IsOpen => _page != Page.Closed;

    public GiftInterface(UiManager ui, CoopSave save, NetClient net, ModSettings settings) {
        _ui = ui;
        _save = save;
        _net = net;
        _settings = settings;

        var root = Rect("SSMP Rosary gifts", UiManager.UiGameObject!.transform, 0, 0, 0, 0);
        Stretch(root);
        var canvas = root.gameObject.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 31000;
        root.gameObject.AddComponent<GraphicRaycaster>();
        _notice = Label(root, 0, 335, 1000, 66, 24);
        _notice.gameObject.AddComponent<Outline>().effectColor = Color.black;

        var shade = Rect("Modal backdrop", root, 0, 0, 0, 0);
        Stretch(shade);
        shade.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .64f);
        _shade = shade.gameObject;
        _panel = Rect("Dialogue", shade, 0, 0, 1180, 600);
        _panel.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .86f);
        _title = Label(_panel, 0, 0, 870, 60, 44);
        _body = Label(_panel, 0, 0, 870, 78, 27);
        _amount = Label(_panel, 0, 0, 820, 60, 38);
        _message = Label(_panel, 0, 0, 920, 48, 22);
        _message.color = new Color(.83f, .83f, .83f);
        for (var i = 0; i < 8; i++) {
            var index = i;
            var action = MakeButton(_panel, 0, 0, 324, 48, () => Press(index));
            var hover = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            hover.callback.AddListener(_ => {
                if (_closing || !action.Button.interactable || index >= _choices.Count) return;
                _focus = index;
                ShowFocus();
            });
            action.Button.gameObject.AddComponent<EventTrigger>().triggers.Add(hover);
            _buttons.Add(action);
        }
        _selection = Rect("Menu selection", _panel, 0, 0, 0, 48);
        _shade.SetActive(false);
    }

    private static RectTransform Rect(string name, Transform parent, float x, float y, float w, float h) {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(w, h);
        return rect;
    }

    private static void Stretch(RectTransform rect) {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static Text Label(Transform parent, float x, float y, float w, float h, int size) {
        var text = Rect("Label", parent, x, y, w, h).gameObject.AddComponent<Text>();
        text.font = Resources.FontManager.UIFontRegular;
        text.fontSize = size;
        text.alignment = TextAnchor.MiddleCenter;
        text.supportRichText = false;
        text.raycastTarget = false;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 17;
        text.resizeTextMaxSize = size;
        return text;
    }

    private static (Button Button, Text Label) MakeButton(Transform parent, float x, float y, float w, float h, Action press) {
        var rect = Rect("Gift action", parent, x, y, w, h);
        rect.gameObject.AddComponent<Image>().color = Color.clear;
        var label = Label(rect, 0, 0, w - 36, h, 26);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = label;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => press());
        return (button, label);
    }

    private static bool InSettings => UIManager.instance is {
        uiState: UIState.PAUSED, menuState: MainMenuState.OPTIONS_MENU
    };

    public void Tick() {
        if (!_net.IsConnected || global::GameManager.instance == null ||
            global::GameManager.instance.GameState == GameState.MAIN_MENU) {
            if (IsOpen || _notice.text.Length != 0) Reset();
            return;
        }
        if (!IsOpen) {
            if (_notice.text.Length != 0 && Time.unscaledTime >= _toastUntil) _notice.text = "";
            return;
        }
        if (!Application.isFocused || UiManager.InternalChatBox.IsOpen || !InSettings || CoopMessageBox.IsOpen) {
            Reset();
            return;
        }
        if (_closing) {
            if (!ClosingButtonHeld()) {
                Reset();
                _notice.text = _toast;
                _toastUntil = Time.unscaledTime + 4;
            }
            return;
        }
        if (Time.unscaledTime >= _nextRefresh) {
            _nextRefresh = Time.unscaledTime + .2f;
            Render();
        }
        if (Time.frameCount == _openedFrame || _choices.Count == 0) return;
        if (_waitingForRelease) {
            _waitingForRelease = ClosingButtonHeld();
            _lastActionFrame = Time.frameCount;
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape) || Pad(InputControlType.Action2)) {
            Back();
        } else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) ||
                   Input.GetKeyDown(KeyCode.Space) || Pad(InputControlType.Action1)) {
            Press(_focus);
        } else {
            var delta = Input.GetKeyDown(KeyCode.LeftArrow) || Pad(InputControlType.DPadLeft) || Pad(InputControlType.LeftStickLeft) ? -1 :
                Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.Tab) || Pad(InputControlType.DPadRight) || Pad(InputControlType.LeftStickRight) ? 1 :
                Input.GetKeyDown(KeyCode.UpArrow) || Pad(InputControlType.DPadUp) || Pad(InputControlType.LeftStickUp) ? -2 :
                Input.GetKeyDown(KeyCode.DownArrow) || Pad(InputControlType.DPadDown) || Pad(InputControlType.LeftStickDown) ? 2 : 0;
            if (delta != 0) {
                var next = Mathf.Clamp(_focus + delta, 0, _choices.Count - 1);
                while (next >= 0 && next < _choices.Count && !_choices[next].Enabled) {
                    next += System.Math.Sign(delta);
                }
                if (next >= 0 && next < _choices.Count) _focus = next;
                ShowFocus();
            }
        }
    }

    private static bool Pad(InputControlType control) => InputManager.ActiveDevice.GetControl(control).WasPressed;

    private static bool ClosingButtonHeld() => Input.GetKey(KeyCode.Escape) || Input.GetKey(KeyCode.Return) ||
        Input.GetKey(KeyCode.KeypadEnter) || Input.GetKey(KeyCode.Space) || Input.GetMouseButton(0) ||
        InputManager.ActiveDevice.GetControl(InputControlType.Action1).IsPressed ||
        InputManager.ActiveDevice.GetControl(InputControlType.Action2).IsPressed;

    public void OpenFromSettings() {
        if (!InSettings || IsOpen || !_net.IsConnected || UiManager.InternalChatBox.IsOpen ||
            CoopMessageBox.IsOpen || InputHandler.Instance?.inputActions is not { } actions) return;
        _toast = "";
        _waitingForRelease = ClosingButtonHeld();
        _openedFrame = Time.frameCount;
        _lastActionFrame = _openedFrame;
        _heroActions = actions;
        _heroEnabled = actions.Enabled;
        _keysEnabled = _settings.Keybinds.Enabled;
        actions.ClearInputState();
        actions.Enabled = false;
        _settings.Keybinds.ClearInputState();
        _settings.Keybinds.Enabled = false;
        _lastSelection = EventSystem.current?.currentSelectedGameObject;
        foreach (var system in UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None)) {
            if (!system.isActiveAndEnabled || !system.sendNavigationEvents) continue;
            _navigation.Add(system);
            system.sendNavigationEvents = false;
        }
        EventSystem.current?.SetSelectedGameObject(null);
        _cursorVisible = Cursor.visible;
        Cursor.visible = true;
        _notice.text = "";
        _shade.SetActive(true);

        _peer = "";
        Go(Page.Peers);
    }

    public void Reset() {
        if (IsOpen) {
            if (_heroActions != null) {
                _heroActions.ClearInputState();
                _heroActions.Enabled = _heroEnabled;
                _heroActions = null;
            }
            _settings.Keybinds.ClearInputState();
            _settings.Keybinds.Enabled = _keysEnabled;
            foreach (var system in _navigation) {
                if (system != null) system.sendNavigationEvents = true;
            }
            _navigation.Clear();
            if (_lastSelection != null && _lastSelection.activeInHierarchy) {
                EventSystem.current?.SetSelectedGameObject(_lastSelection);
            }
            _lastSelection = null;
            Cursor.visible = _cursorVisible;
        }
        _closing = false;
        _page = Page.Closed;
        _shade.SetActive(false);
        _notice.text = "";
        _nextRefresh = 0;
    }

    private void Go(Page page) {
        _page = page;
        _focus = 0;
        _error = "";
        Render();
    }

    private void Back() {
        if (_page == Page.Confirm) Go(Page.Amount);
        else if (_page != Page.Peers) Go(Page.Peers);
        else _closing = true;
    }

    private void SendGift(GiftPeer peer) {
        if (_save.GiftRosaries(peer.Key, _value) is { } error) {
            _error = error;
            Render();
            return;
        }
        _toast = Pick($"Sending {_value} rosaries to {peer.Name}", $"正在向 {peer.Name} 赠送 {_value} 枚念珠");
        _closing = true;
    }

    private void Render() {
        _save.BeginGiftExchange();
        var peers = _save.GiftPeers;
        var peer = peers.FirstOrDefault(p => p.Key == _peer);
        var cash = _save.LooseRosaries;
        _choices.Clear();
        _amount.text = "";
        _message.text = _error.Length != 0 ? _error : InputHandler._controllerPressed
            ? Pick("D-pad to move · A to select · B to go back", "方向键移动 · A 确认 · B 返回")
            : Pick("Arrow keys to move · Enter to select · Esc to go back", "方向键移动 · 回车确认 · Esc 返回");

        if (_page == Page.Guidance) {
            ShowGuidance();
        } else if (_page == Page.Peers) {
            ShowPeers(peers, peer, cash);
        } else if (peer == null) {
            _title.text = Pick("Teammate unavailable", "队友已离线");
            _body.text = Pick("Choose another teammate or come back later.", "可以选择其他队友，或稍后再试。");
            Choice(Pick("Back", "返回"), () => Go(Page.Peers));
        } else if (_page == Page.Confirm) {
            ShowConfirmation(peer, cash);
        } else {
            ShowAmount(peer, cash);
        }
        _focus = Mathf.Clamp(_focus, 0, _choices.Count - 1);
        if (!_choices[_focus].Enabled) _focus = _choices.FindIndex(choice => choice.Enabled);
        var height = 430 + 55 * ((_choices.Count + 1) / 2);
        _panel.sizeDelta = new Vector2(_panel.sizeDelta.x, height);
        var top = height / 2f - 90;
        _title.rectTransform.anchoredPosition = new Vector2(0, top);
        _body.rectTransform.anchoredPosition = new Vector2(0, top - 72);
        _amount.rectTransform.anchoredPosition = new Vector2(0, top - 144);
        _message.rectTransform.anchoredPosition = new Vector2(0, -height / 2f + 70);
        if (Time.frameCount == _openedFrame) PrepareDialogue();
        for (var i = 0; i < _buttons.Count; i++) {
            var (button, label) = _buttons[i];
            button.gameObject.SetActive(i < _choices.Count);
            if (i >= _choices.Count) continue;
            button.interactable = _choices[i].Enabled;
            label.text = _choices[i].Label;
            var x = i == _choices.Count - 1 && i % 2 == 0 ? 0 : i % 2 == 0 ? -174 : 174;
            ((RectTransform) button.transform).anchoredPosition = new Vector2(x, top - 218 - (i / 2) * 55);
        }
        ShowFocus();
    }

    private void ShowPeers(IReadOnlyList<GiftPeer> peers, GiftPeer? peer, int cash) {
        if (peer == null && peers.Count > 0) {
            peer = peers[0];
            _focus = peers.Count > 1 ? 2 : 0;
        }
        _peer = peer?.Key ?? "";
        _title.text = Pick("Gift rosaries", "赠送念珠");
        _body.text = peer == null ? Pick("Waiting for teammates", "正在等待队友就绪") :
            peer.Pending ? Pick($"{peer.Name}\nWaiting for delivery", $"{peer.Name}\n上一笔赠送待到账") : peer.Name;
        _amount.text = Pick($"Carrying {cash} loose rosaries", $"身上有 {cash} 枚散装念珠");
        if (peers.Count > 1) {
            void Move(int delta) {
                var i = peers.ToList().FindIndex(p => p.Key == _peer);
                _peer = peers[(i + delta + peers.Count) % peers.Count].Key;
                Render();
            }
            Choice(Pick("Previous teammate", "上一位队友"), () => Move(-1));
            Choice(Pick("Next teammate", "下一位队友"), () => Move(1));
        }
        Choice(Pick("Choose amount", "选择数量"), () => { _value = 1; Go(Page.Amount); },
            peer is { Pending: false } && cash > 0);
        if (_ui.NeedleSelection.HasChoices) {
            Choice(Pick("Choose needle target", "选择绣针指引队友"), () => {
                _guidePage = 0;
                Go(Page.Guidance);
            });
        }
        Choice(Pick("Close", "关闭"), () => _closing = true);
    }

    private void ShowGuidance() {
        const int pageSize = 4;
        var selection = _ui.NeedleSelection;
        var players = selection.Choices();
        var current = selection.Target;
        var lastPage = System.Math.Max(0, (players.Length - 1) / pageSize);
        _guidePage = Mathf.Clamp(_guidePage, 0, lastPage);
        _title.text = Pick("Silk needle", "红丝绣针");
        _body.text = players.Length == 0 ? Pick("No visible teammates", "暂无可见队友")
            : current == null ? Pick("Choose a teammate to follow", "选择要跟随的队友")
            : Pick($"Following {current.Username}", $"正在指向 {current.Username}");
        for (var i = _guidePage * pageSize; i < players.Length && i < (_guidePage + 1) * pageSize; i++) {
            var player = players[i];
            var sameName = players.Count(other => other.Username == player.Username) > 1;
            var label = sameName ? $"{player.Username} (#{player.Id})" : player.Username;
            Choice(label, () => {
                selection.Select(player);
                Render();
            });
        }
        if (lastPage > 0) {
            Choice(Pick("Previous page", "上一页"), () => { _guidePage--; Go(Page.Guidance); }, _guidePage > 0);
            Choice(Pick("Next page", "下一页"), () => { _guidePage++; Go(Page.Guidance); }, _guidePage < lastPage);
        }
        Choice(Pick("Back", "返回"), Back);
    }

    private void ShowConfirmation(GiftPeer peer, int cash) {
        _title.text = Pick($"Give to {peer.Name}?", $"赠送给 {peer.Name}？");
        _body.text = cash >= _value
            ? Pick($"After gifting, you will have {cash - _value} left.", $"赠送后剩余 {cash - _value} 枚散装念珠。")
            : Pick("Not enough loose rosaries.", "身上的散装念珠不足。");
        _amount.text = Pick($"{_value} rosaries", $"{_value} 枚念珠");
        Choice(Pick("Back", "返回"), Back);
        Choice(Pick("Confirm gift", "确认赠送"), () => SendGift(peer), !peer.Pending && _value > 0 && _value <= cash);
    }

    private void ShowAmount(GiftPeer peer, int cash) {
        _value = cash > 0 ? Mathf.Clamp(_value, 1, cash) : 0;
        _title.text = Pick($"Gift to {peer.Name}", $"赠送给 {peer.Name}");
        _body.text = Pick($"Carrying {cash} loose rosaries", $"身上有 {cash} 枚散装念珠");
        _amount.text = Pick($"{_value} rosaries", $"{_value} 枚念珠");
        ChooseDelta(-100, cash);
        ChooseDelta(100, cash);
        ChooseDelta(-10, cash);
        ChooseDelta(10, cash);
        ChooseDelta(-1, cash);
        ChooseDelta(1, cash);
        Choice(Pick("Back", "返回"), Back);
        Choice(Pick("Review gift", "核对赠送"), () => Go(Page.Confirm), _value > 0 && !peer.Pending);
    }

    private void ChooseDelta(int delta, int max) {
        Choice(delta > 0 ? $"+{delta}" : delta.ToString(), () => {
            _value = (int)System.Math.Min(max, System.Math.Max(1L, (long)_value + delta));
            Render();
        }, delta < 0 ? _value > 1 : _value < max);
    }

    private void Choice(string name, Action action, bool enabled = true) => _choices.Add((name, action, enabled));

    private void Press(int index) {
        if (_closing || _waitingForRelease || !IsOpen || Time.frameCount == _lastActionFrame || index < 0 ||
            index >= _choices.Count || !_choices[index].Enabled) return;
        _lastActionFrame = Time.frameCount;
        _focus = index;
        _choices[index].Press();
    }

    private void PrepareDialogue() {
        if (!_hasDialogueSkin) _hasDialogueSkin = DialoguePanel.TryStyle(_panel);
        var font = Resources.FontManager.UIFontRegular;
        foreach (var label in _panel.GetComponentsInChildren<Text>(true)) label.font = font;
        _notice.font = font;
        DialoguePanel.AddMenuCursors(_selection);
        foreach (var cursor in _selection.GetComponentsInChildren<Animator>()) {
            cursor.SetTrigger("show");
        }
    }

    private void ShowFocus() {
        for (var i = 0; i < _choices.Count; i++) {
            var (button, label) = _buttons[i];
            var selected = i == _focus;
            label.color = !button.interactable ? Color.gray : selected ? Color.white : new Color(.84f, .84f, .84f);
            label.fontStyle = selected && _selection.childCount == 0 ? FontStyle.Bold : FontStyle.Normal;
            if (!selected) continue;
            _selection.anchoredPosition = ((RectTransform) button.transform).anchoredPosition;
            var width = Mathf.Min(label.preferredWidth, label.rectTransform.rect.width);
            _selection.sizeDelta = new Vector2(width + 34, 48);
        }
    }
}
