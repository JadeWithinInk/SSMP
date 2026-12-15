using GlobalEnums;
using SSMP.Game.Client;
using SSMP.Game.Client.Save;
using UnityEngine;
using UnityEngine.UI;

namespace SSMP.Ui;

internal partial class UiManager {
    private EncounterRound? _openingReport;
    private double _openReportUntil;

    internal EncounterRound? TickReportShortcut() {
        if (EncounterDps.LastRound is not { Shortcut.Closed: false } round) return null;
        if (!_modSettings.ShowEncounterDps || !_netClient.IsConnected || _netClient.UpdateManager.RestoringQuickWorld ||
            EncounterDps.Active || _battleReport is { IsOpen: true }) {
            round.Shortcut.Close();
            return null;
        }

        var game = GameManager.SilentInstance;
        var hero = HeroController.SilentInstance;
        var input = InputHandler.Instance;
        var playing = game is {
            profileID: > 0, GameState: GameState.PLAYING, isPaused: false,
            IsInSceneTransition: false, RespawningHero: false,
            playerData: {
                health: > 0, isInventoryOpen: false,
                permadeathMode: PermadeathModes.Off or PermadeathModes.On
            }
        } &&
                      UIManager.instance?.uiState == UIState.PLAYING &&
                      GameCameras.SilentInstance is { IsInCinematic: false } &&
                      _coopSave is { CanReadReport: true } && EncounterDps.Paused?.Invoke() != true &&
                      hero != null && hero.isActiveAndEnabled && !hero.cState.dead && !hero.cState.transitioning &&
                      !hero.cState.hazardDeath && !hero.cState.hazardRespawning && input != null;
        var ready = playing && hero!.CanInput() && !hero.controlReqlinquished && !hero.IsInputBlocked() &&
                    input!.PauseAllowed && !game!.playerData.disablePause;
        var listen = playing && Application.isFocused && !CoopMessageBox.IsOpen && !InternalChatBox.IsOpen &&
                     _loanInterface is not { IsOpen: true } && _quickSave is not { IsOpen: true } &&
                     _connectInterface.PersonalTextInputActive == false;
        var visible = ready && !HudGlobalHide.IsHidden && GameCameras.instance.IsHudVisible &&
                      GameCameras.instance.mainCamera != null;
        var map = listen && (visible || round.Shortcut.Started) ? input!.inputActions.QuickMap : null;
        if (round.Shortcut.Tick(Time.realtimeSinceStartupAsDouble, visible, listen,
                map?.WasPressed == true, map?.IsPressed == true, map?.WasReleased == true)) {
            if (!input!.inputActions.Pause.WasPressed && !input.inputActions.OpenInventory.WasPressed) {
                game!.StartCoroutine(game.PauseGameToggle(false));
                if (game.isPaused && UM.uiState == UIState.PAUSED) {
                    _openingReport = round;
                    _openReportUntil = Time.realtimeSinceStartupAsDouble + 2;
                }
            }
            return null;
        }
        return visible && listen && !round.Shortcut.Closed ? round : null;
    }

    private bool ContinueQuickReport() {
        if (_openingReport != EncounterDps.LastRound || EncounterDps.Active || !_netClient.IsConnected ||
            _coopSave is not { CanReadReport: true } || CoopMessageBox.IsOpen || InternalChatBox.IsOpen ||
            Time.realtimeSinceStartupAsDouble >= _openReportUntil || UM == null || UM.uiState != UIState.PAUSED) {
            _openingReport = null;
            return false;
        }
        if (UM.menuState != MainMenuState.PAUSE_MENU || !InputHandler.Instance.PauseAllowed) return true;
        _openingReport = null;
        UpdateQuickSaveEntry();
        if (_reportEntry == null || !_reportEntry.isActiveAndEnabled) return false;
        OpenBattleReport(_reportEntry, true);
        return true;
    }

    private void OpenBattleReport(MenuButton entry, bool quick) {
        _battleReport ??= new EncounterReportMenu(UiGameObject!.transform, message => {
            if (_netClient.IsConnected) _netClient.UpdateManager.SetChatMessage(message);
        });
        _battleReport.Open(entry, quick);
    }
}
