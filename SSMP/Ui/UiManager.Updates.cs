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
    private float _promptUntil = -1;

    private void OpenUpdates(bool check, VersionConflict? conflict = null, UpdatePage page = UpdatePage.Notes) {
        if (_updateMenu is { IsOpen: true } || _bugReportMenu is { IsOpen: true } ||
            _loanInterface is { IsOpen: true } || _coopSave?.SteelPending == true) return;
        var source = _pauseSettings is { IsOpen: true } ? _pauseSettings.Root : _connectInterface.MenuRoot;
        if (!source.activeInHierarchy) return;
        _promptUntil = -1;
        if (check) {
            _automaticRequest = false;
            _updates.Check();
        }
        _updateMenu ??= new UpdateMenu(UiGameObject!.transform, _modSettings, _updates, RefreshUpdateLabel);
        _updateMenu.Open(source, conflict == null ? page : UpdatePage.Conflict, conflict, check);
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
        if (_promptUntil < 0) return;
        if (!_connectGroup.IsActive() || !_connectInterface.CanPromptForUpdate ||
            _requestedSteamLobby != null || _returnAfterSave != null || _isSlotSelectionActive ||
            _bugReportMenu is { IsOpen: true } || SceneUtil.GetCurrentSceneName() != "Menu_Title" ||
            EventSystem.current?.currentSelectedGameObject?.GetComponent<InputField>() is { isFocused: true } ||
            Time.unscaledTime > _promptUntil) {
            _promptUntil = -1;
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
        _promptUntil = -1;
        if (_modSettings.CheckModUpdates && _modSettings.ShowUpdatePrompt &&
            _updates.ShouldPrompt(_modSettings.LastPromptedVersion, _modSettings.SkippedVersion)) {
            OpenUpdates(false, page: UpdatePage.Notice);
        }
    }
}
