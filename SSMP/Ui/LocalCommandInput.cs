using System;
using GlobalEnums;
using SSMP.Game.Settings;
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
    private HeroActions? _actions;
    private GameObject? _previous;
    private bool _heroEnabled, _keysEnabled, _pauseAllowed;
    private int _opened;

    internal bool IsOpen => _actions != null;

    internal LocalCommandInput(ModSettings settings, Action<string> run) : base(new ComponentGroup(),
        new Vector2(305, 42), new Vector2(560, 42), "", Lang.Pick("Local command · /help", "本地命令 · /help"), 256) {
        _settings = settings;
        _run = run;
        AnchorToLeftEdge();
        Text.supportRichText = false;
        InputField.navigation = new Navigation { mode = Navigation.Mode.None };
        InputField.lineType = InputField.LineType.SingleLine;
        SetActive(false);
    }

    internal bool Tick(bool blocked) {
        if (!IsOpen && !_settings.Keybinds.OpenCommands.WasPressed) return false;
        var handler = InputHandler.Instance;
        var game = GameManager.SilentInstance;
        var ui = UIManager.instance;
        if (blocked || !Application.isFocused || handler == null || game == null || ui == null ||
            game.IsInSceneTransition || ui.IsFadingMenu ||
            !(game.GameState == GameState.PLAYING && ui.uiState == UIState.PLAYING ||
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
            _actions = actions;
            _heroEnabled = actions.Enabled;
            _keysEnabled = _settings.Keybinds.Enabled;
            _pauseAllowed = handler.PauseAllowed;
            actions.ClearInputState();
            actions.Enabled = false;
            _settings.Keybinds.ClearInputState();
            _settings.Keybinds.Enabled = false;
            handler.PreventPause();
            SetInput("");
            SetActive(true);
            GameObject.transform.SetAsLastSibling();
            InputField.Select();
            InputField.ActivateInputField();
            return true;
        }

        if (Input.GetKeyDown(KeyCode.Escape)) {
            Close();
        } else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) {
            var command = GetInput().Trim().TrimStart('/');
            Close();
            if (command.Length > 0) _run("/" + command);
        } else if (Time.frameCount > _opened + 1 && !InputField.isFocused) {
            Close();
        }
        return true;
    }

    internal void Close() {
        if (_actions == null) return;
        InputField.DeactivateInputField();
        SetInput("");
        SetActive(false);
        _actions.ClearInputState();
        _actions.Enabled = _heroEnabled;
        _actions = null;
        _settings.Keybinds.ClearInputState();
        _settings.Keybinds.Enabled = _keysEnabled;
        if (_pauseAllowed && InputHandler.Instance != null) InputHandler.Instance.AllowPause();
        if (_previous != null && _previous.activeInHierarchy && EventSystem.current != null) {
            EventSystem.current.SetSelectedGameObject(_previous);
        }
        _previous = null;
    }
}
