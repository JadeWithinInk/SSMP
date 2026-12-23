using GlobalEnums;
using SSMP.Game.Client.Save;
using SSMP.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SSMP.Ui;

internal partial class UiManager {
    private readonly ModUpdates _updates = new(ReleaseFeed.FetchAsync);
    private UpdateMenu? _updateMenu;
    private bool _automaticCheckStarted;
    private bool _automaticRequest;
    private float _lobbyPromptUntil = -1;

    private void OpenUpdates(bool check, VersionConflict? conflict = null, UpdatePage page = UpdatePage.Notes,
        bool fromTitle = false) {
        if (_updateMenu is { IsOpen: true } || _bugReportMenu is { IsOpen: true } ||
            _giftInterface is { IsOpen: true } || _coopSave?.SteelPending == true) return;
        if (_handbook is { IsOpen: true }) {
            if (conflict == null) return;
            _handbook.Close();
        }
        var source = fromTitle ? UM.mainMenuScreen.gameObject :
            _pauseSettings is { IsOpen: true } ? _pauseSettings.Root : _connectInterface.MenuRoot;
        if (!source.activeInHierarchy) return;
        _lobbyPromptUntil = -1;
        if (check) {
            _automaticRequest = false;
            _updates.Check();
        }
        _updateMenu ??= new UpdateMenu(UiGameObject!.transform, _modSettings, _updates, RefreshUpdateLabel);
        _updateMenu.Open(source, conflict == null ? page : UpdatePage.Conflict, conflict, check,
            fromTitle ? UM.mainMenuButtons?.startButton?.gameObject : null);
    }

    private void RefreshUpdateLabel() => _connectInterface.UpdateVersionLabel(
        _updates.Available && _updates.Published != _modSettings.SkippedVersion);

    private void CheckForUpdates() {
        if (!_automaticCheckStarted && _modSettings.CheckModUpdates &&
            SceneUtil.GetCurrentSceneName() == "Menu_Title") {
            _automaticCheckStarted = true;
            if (!_updates.Checking) {
                _automaticRequest = true;
                _updates.Check();
            }
        }
        if (_automaticRequest && !_modSettings.CheckModUpdates) {
            _updates.Cancel();
            _automaticRequest = false;
        }
        if (_updates.Poll()) {
            _automaticRequest = false;
            RefreshUpdateLabel();
            _updateMenu?.Checked();
        }
        var prompt = _modSettings.CheckModUpdates && _modSettings.ShowUpdatePrompt &&
            _updates.ShouldPrompt(_modSettings.SkippedVersion);
        if (prompt && CanPromptAtTitle()) {
            OpenUpdates(false, page: UpdatePage.Notice, fromTitle: true);
            return;
        }
        if (_lobbyPromptUntil < 0) return;
        if (!_connectGroup.IsActive() || !_connectInterface.CanPromptForUpdate ||
            _requestedSteamLobby != null || _returnAfterSave != null || _isSlotSelectionActive ||
            _bugReportMenu is { IsOpen: true } || SceneUtil.GetCurrentSceneName() != "Menu_Title" ||
            EventSystem.current?.currentSelectedGameObject?.GetComponent<InputField>() is { isFocused: true } ||
            Time.unscaledTime > _lobbyPromptUntil) {
            _lobbyPromptUntil = -1;
            return;
        }

        if (_modSettings.LastInstalledVersion != ModVersion.Short) {
            var upgraded = ModUpdates.IsUpgrade(_modSettings.LastInstalledVersion, ModVersion.Short);
            _modSettings.LastInstalledVersion = ModVersion.Short;
            _modSettings.Save();
            if (upgraded && _modSettings.ShowInstalledChanges) {
                OpenUpdates(false, page: UpdatePage.Installed);
                return;
            }
        }
        if (_updates.Checking) return;
        _lobbyPromptUntil = -1;
        if (prompt) OpenUpdates(false, page: UpdatePage.Notice);
    }

    private bool CanPromptAtTitle() {
        if (!Application.isFocused || _requestedSteamLobby != null || _returnAfterSave != null ||
            _openingMultiplayerMenu || _connectGroup.IsActive() || _isSlotSelectionActive ||
            SceneUtil.GetCurrentSceneName() != "Menu_Title" || CoopMessageBox.IsOpen ||
            UM is not { menuState: MainMenuState.MAIN_MENU, IsFadingMenu: false } ui ||
            ui.mainMenuScreen == null || !ui.mainMenuScreen.isActiveAndEnabled ||
            !ui.mainMenuScreen.interactable || ui.mainMenuScreen.alpha < .99f ||
            ui.inputModule == null || EventSystem.current == null ||
            IH is not { acceptingInput: true, inputActions: { } actions }) return false;

        return !actions.MenuSubmit.IsPressed && !actions.MenuCancel.IsPressed &&
            !actions.Pause.IsPressed && !Input.GetMouseButton(0);
    }
}
