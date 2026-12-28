using GlobalEnums;
using SSMP.Game.Client;
using SSMP.Game.Client.Save;
using UnityEngine;

namespace SSMP.Ui;

internal partial class UiManager {
    internal EncounterRound? TickEncounterSummary() {
        if (EncounterDps.LastRound is not { SummaryTimer.Closed: false } round) return null;
        if (!_modSettings.ShowEncounterDps || !_netClient.IsConnected || _netClient.UpdateManager.RestoringQuickWorld ||
            EncounterDps.Active || _battleReport is { IsOpen: true } || _rematch is { IsOpen: true } || RematchLocked) {
            round.SummaryTimer.Close();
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
        var visible = ready && !HudGlobalHide.IsHidden && GameCameras.instance.IsHudVisible &&
                      GameCameras.instance.mainCamera != null;
        round.SummaryTimer.Tick(Time.realtimeSinceStartupAsDouble, visible);
        if (!visible || round.SummaryTimer.Closed || !Application.isFocused || CoopMessageBox.IsOpen ||
            EnteringCommand || _giftInterface is { IsOpen: true } || _quickSave is { IsOpen: true } ||
            _connectInterface.PersonalTextInputActive) return null;
        return round;
    }
}
