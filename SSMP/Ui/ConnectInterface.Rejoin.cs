using System;
using SSMP.Game;
using SSMP.Game.Settings;
using SSMP.Ui.Component;
using SSMP.Ui.Util;
using SSMP.Util;
using Steamworks;
using UnityEngine;

namespace SSMP.Ui;

internal partial class ConnectInterface {
    private readonly Func<bool> _canJoin;
    private CSteamID _joiningSteamLobby;
    private TextComponent _returnDetail = null!;
    private ButtonComponent _returnButton = null!, _forgetButton = null!;
    internal RoomJoin? CurrentJoin { get; private set; }

    private bool CanOfferLastRoom => _canJoin() && !_waitingRoomActive && !_isLobbyJoinInProgress &&
        _joiningSteamLobby == CSteamID.Nil && _modSettings.LastRoom is { CanReturn: true };

    private void CreateRecoveryButtons() {
        var y = MenuStartY - 67f * (SteamManager.IsInitialized ? 4 : 3);
        var size = new Vector2(ContentWidth / 2f, 50f);
        _returnButton = new ButtonComponent(_homeGroup, new Vector2(InitialX - size.x / 2f, y), size,
            Lang.Pick("Rejoin room", "回到房间"), 27);
        _forgetButton = new ButtonComponent(_homeGroup, new Vector2(InitialX + size.x / 2f, y), size,
            Lang.Pick("Forget room", "忘记房间"), 27);
        _returnDetail = new TextComponent(_homeGroup, new Vector2(InitialX, y - 38f),
            new Vector2(ContentWidth, 28f), "", 21, alignment: TextAnchor.MiddleCenter);
        _returnDetail.GameObject.GetComponent<UnityEngine.UI.Text>().supportRichText = false;
        _returnDetail.SetColor(CenteredMenuStyle.Muted);
        _returnButton.SetOnPress(RejoinLastRoom);
        _forgetButton.SetOnPress(() => {
            if (!CanOfferLastRoom) return;
            _modSettings.LastRoom = null;
            _modSettings.Save();
            UpdateMenuChrome();
            PadNavigation.StartOver();
        });
    }

    internal void RejoinLastRoom() {
        if (!CanOfferLastRoom || _modSettings.LastRoom is not { } room || !ValidateUsername(out _)) return;
        switch (room.Entry) {
            case RoomEntry.Direct:
                SwitchTab(Tab.DirectIp);
                _addressInput.SetInput(room.Destination);
                _portInput.SetInput(room.Port.ToString());
                JoinDirect(room);
                break;
            case RoomEntry.RoomCode:
                SwitchTab(Tab.Matchmaking);
                _lobbyIdInput.SetInput(room.Destination);
                JoinByCode(room);
                break;
            case RoomEntry.Steam:
                if (!SteamManager.IsInitialized) {
                    ShowFeedback(Color.red, Lang.Pick("Steam is unavailable.", "Steam 不可用。"));
                    return;
                }
                SwitchTab(Tab.Steam);
                var presence = SteamFriends.GetFriendRichPresence(new CSteamID(room.SteamHost), "connect");
                var lobby = ulong.TryParse(presence, out var current) && current != 0 ? current : room.SteamLobby;
                StartSteamJoin(new CSteamID(lobby), BeginJoin(new LastRoom { Entry = RoomEntry.Steam }, room));
                ShowFeedback(Color.yellow, Lang.Pick("Rejoining the room…", "正在回到房间……"), stays: true);
                break;
        }
    }

    private RoomJoin BeginJoin(LastRoom room, LastRoom? returning = null) {
        ClearJoinAttempt();
        return CurrentJoin = new RoomJoin(room, returning);
    }

    private void ClearJoinAttempt() {
        CurrentJoin?.CancelAutomation();
        CurrentJoin = null;
        _joiningSteamLobby = CSteamID.Nil;
        _pendingHolePunchRetryLobbyId = null;
        ResetConnectionButtons();
    }

    internal void CancelReturnAttempt() {
        if (CurrentJoin is not { IsReturn: true }) return;
        ClearJoinAttempt();
        _waitingForHost = false;
        LeaveJoinedRoomEvent?.Invoke();
    }

    internal void StartSteamJoin(CSteamID lobby, RoomJoin? attempt = null) {
        if (attempt == null) BeginJoin(new LastRoom { Entry = RoomEntry.Steam });
        _joiningSteamLobby = lobby;
        SteamManager.JoinLobby(lobby);
    }

    internal void ReadyForReturn(RoomJoin join) {
        if (CurrentJoin != join || !_waitingRoomActive || WaitingRoomHosting || !join.TakeReady()) return;
        _waitingRoomLocalReady = true;
        WaitingRoomReadyToggled?.Invoke(true);
        RefreshWaitingRoom();
    }
}
