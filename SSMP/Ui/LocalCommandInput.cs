using System;
using GlobalEnums;
using SSMP.Game.Settings;
using SSMP.Networking.Packet.Data;
using SSMP.Ui.Chat;
using SSMP.Ui.Component;
using SSMP.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SSMP.Ui;

internal sealed class LocalCommandInput : InputComponent {
    private readonly ModSettings _settings;
    private readonly Action<string> _run;
    private readonly Action<string> _send;
    private GameObject? _previous;
    private bool _pauseAllowed, _commandOnly, _composing, _placeCaret;
    private int _opened;

    internal bool IsOpen { get; private set; }

    internal LocalCommandInput(ModSettings settings, Action<string> run, Action<string> send) : base(new ComponentGroup(),
        new Vector2(305, 42), new Vector2(560, 42), "", Lang.Pick("Room chat · /help", "房间聊天 · /help"), ChatMessage.MaxLength) {
        _settings = settings;
        _run = run;
        _send = send;
        AnchorToLeftEdge();
        Text.supportRichText = false;
        Text.alignment = TextAnchor.MiddleLeft;
        InputField.navigation = new Navigation { mode = Navigation.Mode.None };
        InputField.lineType = InputField.LineType.SingleLine;
        SetActive(false);
    }

    internal bool Tick(bool connected, bool waiting, bool blocked) {
        var commands = Input.GetKeyDown(KeyCode.Slash) || _settings.Keybinds.OpenCommands.WasPressed;
        var enter = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
        if (!IsOpen && (!commands && !(connected && enter) || !_settings.Keybinds.Enabled)) return false;
        var handler = InputHandler.Instance;
        var game = GameManager.SilentInstance;
        var ui = UIManager.instance;
        if (blocked || !Application.isFocused || handler == null || game == null || ui == null ||
            game.IsInSceneTransition || ui.IsFadingMenu ||
            !(waiting || game.GameState == GameState.PLAYING && ui.uiState == UIState.PLAYING ||
              connected && game.GameState == GameState.CUTSCENE ||
              game.GameState == GameState.MAIN_MENU && ui.uiState == UIState.MAIN_MENU_HOME)) {
            Close();
            return false;
        }

        if (!IsOpen) {
            if (handler.inputActions is not { } actions || EventSystem.current == null ||
                game.inventoryFSM is { Active: true, ActiveStateName: not ("Closed" or "Can Open Inventory?") } ||
                Object.FindObjectsByType<BossChallengeUI>(FindObjectsSortMode.None).Length > 0 ||
                Object.FindObjectsByType<BossDoorChallengeUI>(FindObjectsSortMode.None).Length > 0) return false;
            _previous = EventSystem.current.currentSelectedGameObject;
            if (_previous != null && _previous.TryGetComponent<InputField>(out var field) && field.isFocused) return false;
            _opened = Time.frameCount;
            IsOpen = true;
            _commandOnly = commands;
            _placeCaret = commands;
            _composing = false;
            _pauseAllowed = handler.PauseAllowed;
            ChatHeldKeys.Open(actions);
            handler.PreventPause();
            SetInput(commands ? "/" : "");
            SetActive(true);
            GameObject.transform.SetAsLastSibling();
            InputField.Select();
            InputField.ActivateInputField();
            return true;
        }

        if (_placeCaret && InputField.isFocused) {
            InputField.MoveTextEnd(false);
            _placeCaret = false;
        }
        var composing = !string.IsNullOrEmpty(Input.compositionString);
        var confirming = composing || _composing;
        _composing = composing;
        if (confirming) {
            if (!InputField.isFocused) InputField.ActivateInputField();
        } else if (Input.GetKeyDown(KeyCode.Escape)) {
            Close();
        } else if (enter) {
            var line = GetInput().Trim();
            Close();
            if (_commandOnly || line.StartsWith("/", StringComparison.Ordinal)) {
                var command = line.TrimStart('/');
                if (command.Length > 0) _run("/" + command);
            } else if (connected && line.Length > 0) {
                _send(line);
            }
        } else if (Time.frameCount > _opened + 1 && !InputField.isFocused) {
            Close();
        }
        return true;
    }

    internal void Close() {
        if (!IsOpen) return;
        IsOpen = false;
        ChatHeldKeys.Close();
        InputField.DeactivateInputField();
        SetInput("");
        SetActive(false);
        if (_pauseAllowed && InputHandler.Instance != null) InputHandler.Instance.AllowPause();
        if (_previous != null && _previous.activeInHierarchy && EventSystem.current != null) {
            EventSystem.current.SetSelectedGameObject(_previous);
        }
        _previous = null;
    }
}
