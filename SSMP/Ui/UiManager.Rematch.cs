using System.Collections;
using GlobalEnums;
using SSMP.Game.Client.Save;
using SSMP.Ui.Component;
using UnityEngine;
using UnityEngine.UI;

namespace SSMP.Ui;

internal partial class UiManager {
    private const string RematchButtonKey = "SSMPRematch";
    private MenuButton? _rematchEntry;
    private RematchMenu? _rematch;
    private GameManager? _pendingMenuReturn;
    private bool _returningFromRematch, _skipReturnSave, _rematchInputsLocked;

    private bool RematchProtected => _coopSave?.RematchProtected == true;
    private bool RematchLocked => _coopSave is { RematchBusy: true } or { RematchState: RematchPhase.Results } ||
        _returningFromRematch;

    private IEnumerator PrepareMenuReturn(GameManager game, bool save) {
        _pendingMenuReturn = game;
        _returningFromRematch = RematchProtected;
        _skipReturnSave = !save;
        try {
            _rematch?.Close();
            if (_returningFromRematch && save) {
                var until = Time.realtimeSinceStartup + 100f;
                while (!_skipReturnSave && RematchProtected && Time.realtimeSinceStartup < until &&
                       game != null && _returningManager == null) yield return null;
                if (!RematchProtected) _returningFromRematch = false;
            }

            if (game == null || game != GM || _returningManager != null || game.GameState == GameState.MAIN_MENU) yield break;
            var leave = ReturnToMainMenuAfterSceneLoad(!_skipReturnSave && !_returningFromRematch);
            while (leave.MoveNext()) yield return leave.Current;
        } finally {
            _pendingMenuReturn = null;
            _returningFromRematch = _skipReturnSave = false;
        }
    }

    private bool RematchBlocked => !_netClient.IsConnected || _coopSave == null || _pendingMenuReturn != null ||
        _returningManager != null || _coopSave.SteelPending || CoopMessageBox.IsOpen ||
        _handbook is { IsOpen: true } || _battleReport is { IsOpen: true } || _pauseSettings is { IsOpen: true } ||
        _updateMenu is { IsOpen: true } || _bugReportMenu is { IsOpen: true } || EnteringCommand;

    private void OpenRematch() {
        if (RematchBlocked || _rematchEntry == null || _quickSave is { IsOpen: true } ||
            _giftInterface is { IsOpen: true }) return;
        _rematch ??= new RematchMenu(UiGameObject!.transform, _coopSave!);
        _rematch.Open(_rematchEntry);
    }

    private bool TickRematch() {
        if (RematchLocked != _rematchInputsLocked) {
            _rematchInputsLocked = RematchLocked;
            if (_rematchInputsLocked) {
                _quickSave?.Reset();
                _giftInterface?.Reset();
            }
        }
        var prompt = _coopSave?.RematchState is RematchPhase.Inviting or RematchPhase.Results;
        if (!prompt && _rematch is not { IsOpen: true }) return false;
        if (RematchBlocked || GM == null || GM.IsInSceneTransition || UM == null ||
            GM.GameState is not (GameState.PLAYING or GameState.PAUSED)) {
            _rematch?.Close();
            return false;
        }

        if (prompt && _rematch is not { IsOpen: true } && !UM.IsFadingMenu && !GM.playerData.isInventoryOpen &&
            (UM.uiState == UIState.PLAYING || RematchMenu.InPause)) {
            _rematch ??= new RematchMenu(UiGameObject!.transform, _coopSave!);
            _rematch.Open(RematchMenu.InPause ? _rematchEntry : null);
        }
        if (_rematch is not { IsOpen: true }) return false;
        _rematch.Tick();
        return true;
    }
}
