using System;
using System.Collections.Generic;
using System.Linq;
using SSMP.Networking.Packet.Data;
using SSMP.Networking.Server;

namespace SSMP.Game.Server;

internal abstract partial class ServerManager {
    private sealed record WaitingPlayer(ServerPlayerData Player, NetServerClient Client, ServerInfo Info) {
        internal bool Ready;
    }
    private readonly BossParty _bossParty = new();
    private readonly Dictionary<ushort, WaitingPlayer> _waitingForBoss = new();
    private sealed record LobbyHold(ServerPlayerData Host, int? RematchSize);
    private LobbyHold? _lobbyHold;
    private bool BossLobbyClosed => _bossParty.Waiting || _lobbyHold != null;

    internal Action? HoldBossLobbyForLoad() => HoldBossLobby(null);

    internal Action? HoldBossLobbyForRematch(ushort[] peers) => peers.Length == 0 ? null : HoldBossLobby(peers);

    private Action? HoldBossLobby(ushort[]? peers) {
        lock (_bossParty) {
            if (_lobbyHold != null) return null;
            var host = _playerData.Values.FirstOrDefault(IsRoomHost);
            if (host == null || host.Disconnecting) return null;
            if (peers != null && (_bossParty.Waiting || peers.Length + 1 != _playerData.Count ||
                _playerData.Values.Any(p => p.Disconnecting || p != host && !peers.Contains(p.Id)))) return null;

            var hold = _lobbyHold = new LobbyHold(host, peers?.Length + 1);
            return () => {
                lock (_bossParty) {
                    if (!ReferenceEquals(_lobbyHold, hold)) return;
                    _lobbyHold = null;
                    ReleaseWaitingPlayers();
                }
            };
        }
    }

    private ServerPlayerData[] ConnectedPlayers() {
        lock (_bossParty) {
            return _playerData.Values.Concat(_waitingForBoss.Values.Select(w => w.Player)).ToArray();
        }
    }

    private static BossParty.Seat SeatOf(ServerPlayerData player) =>
        new(player.Id, player.RoomsEntered, player.CurrentScene);

    private static BossParty.Seat RetainedSeat(ServerPlayerData player) =>
        player.PendingRescue == 0 ? SeatOf(player) :
            new BossParty.Seat(player.Id, player.RoomsEntered, SceneOf(player.CurrentScene));

    private BossParty.Seat[] RemainingSeats() => _playerData.Values.Select(RetainedSeat).ToArray();

    private void ResumeReturnedParty(string scene) {
        if (!_bossParty.Waiting) return;
        foreach (var player in _playerData.Values) {
            if (player.CurrentScene == scene && !player.DiedForGood) ResumeParty(player);
        }
    }

    private void ResumeParty(ServerPlayerData player) {
        if (!_bossParty.Waiting || _playerData.Values.Any(other => other.PendingRescue != 0 &&
                SceneOf(other.CurrentScene) == player.CurrentScene)) return;
        foreach (var (path, number, victory) in _bossParty.Resume(SeatOf(player))) {
            var recipient = _netServer.GetUpdateManagerForClient(player.Id);
            recipient?.AddBossRoomUpdateData(new BossRoomUpdate {
                Kind = BossRoomUpdateKind.PartyStarted, Visit = player.RoomsEntered, Path = path,
                SceneName = player.CurrentScene, Fight = number
            });
            if (victory.Length > 0) {
                recipient?.AddBossRoomUpdateData(new BossRoomUpdate {
                    Kind = BossRoomUpdateKind.PartyFinished, Visit = player.RoomsEntered, Path = path,
                    SceneName = player.CurrentScene, Fight = number, VariableName = victory
                });
            }
        }
    }

    // The lobby acknowledges its first handshake before we send the second, even when the fight has already ended.
    private void OnWaitingReady(ushort id) {
        lock (_bossParty) {
            if (_waitingForBoss.TryGetValue(id, out var waiting)) {
                waiting.Ready = true;
            }
            ReleaseWaitingPlayers();
        }
    }

    private void ReleaseWaitingPlayers() {
        if (BossLobbyClosed) {
            return;
        }
        foreach (var waiting in _waitingForBoss.Values.Where(w => w.Ready).ToArray()) {
            _waitingForBoss.Remove(waiting.Player.Id);
            if (!_netServer.IsCurrent(waiting.Client)) continue;
            waiting.Info.WaitingForBoss = false;
            waiting.Client.WaitingForBoss = false;
            waiting.Info.ServerSettingsUpdate = new ServerSettingsUpdate { ServerSettings = InternalServerSettings };
            AdmitPlayer(waiting.Player, waiting.Info);
            waiting.Client.ConnectionManager.SendServerInfo(waiting.Info);
        }
    }

    private bool HandlePartyUpdate(ushort id, BossRoomUpdate update) {
        if (update.Kind == BossRoomUpdateKind.LobbyReady) {
            return true;
        }
        if (update.Kind is not (BossRoomUpdateKind.RequestParty or BossRoomUpdateKind.PartyFinished or BossRoomUpdateKind.PartyStarted)) {
            return false;
        }
        lock (_bossParty) {
            if (!_playerData.TryGetValue(id, out var sender) || sender.RoomsEntered != update.Visit) return true;
            var seat = update.Kind == BossRoomUpdateKind.PartyFinished ? RetainedSeat(sender) : SeatOf(sender);
            if (seat.Scene != update.SceneName) return true;
            if (update.Kind == BossRoomUpdateKind.PartyFinished) {
                if (!_bossParty.Includes(update.Fight, seat, update.Path)) return true;
                if (update.VariableName.Length > 0) {
                    foreach (var peer in _playerData.Values) {
                        var recipient = RetainedSeat(peer);
                        if (peer.Id != id && _bossParty.Includes(update.Fight, recipient)) {
                            _netServer.GetUpdateManagerForClient(peer.Id)?.AddBossRoomUpdateData(new BossRoomUpdate {
                                Kind = BossRoomUpdateKind.PartyFinished, SceneName = recipient.Scene, Visit = recipient.Visit,
                                Path = update.Path, Fight = update.Fight, VariableName = update.VariableName
                            });
                        }
                    }
                }
                _bossParty.Finish(seat, update.Fight, RemainingSeats(), update.VariableName);
                ReleaseWaitingPlayers();
            } else if (update.Kind == BossRoomUpdateKind.RequestParty &&
                       (_lobbyHold == null || _lobbyHold.RematchSize == _playerData.Count)) {
                var number = _bossParty.Request(seat, update.Path, update.Peers, _playerData.Values.Select(SeatOf).ToArray());
                if (number != 0) {
                    SendPartyStart(sender, update.Path, number);
                }
            }
        }
        return true;
    }

    private void SendPartyStart(ServerPlayerData sender, string path, ulong number) {
        foreach (var member in _playerData.Values) {
            if (member.CurrentScene == sender.CurrentScene && (member == sender || _bossParty.Includes(number, SeatOf(member)))) {
                _netServer.GetUpdateManagerForClient(member.Id)?.AddBossRoomUpdateData(new BossRoomUpdate {
                    Kind = BossRoomUpdateKind.PartyStarted, SceneName = member.CurrentScene, Visit = member.RoomsEntered,
                    Path = path, Fight = number
                });
            }
        }
    }
}
