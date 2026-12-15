using System;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    internal Func<string>? LocalDpsName { private get; set; }
    internal bool CanReadReport => _rescue == null && !_held && !QuickBusy && !SteelPending;

    private EncounterRound? CreateDpsRound(string scene, string id, ulong round) {
        if (!_netClient.IsConnected || _netClient.UpdateManager.RestoringQuickWorld || !IsInGame()) return null;
        EncounterDps.SendFinal = SendDps;
        var score = new EncounterRound(scene, id, round, LocalDpsName?.Invoke() ?? _modSettings.Username, LocalKey,
            EncounterDps.TracksHealth);
        foreach (var player in GetCheckedMembers()) {
            if (player.IsInLocalScene) score.Add(player.Id, player.Username, player.SaveKey);
        }

        return score;
    }

    private void TickDps() {
        if (EncounterDps.Current == null && EncounterDps.LastRound?.SummaryTimer.Closed != false) return;
        if (!_netClient.IsConnected || _netClient.UpdateManager.RestoringQuickWorld) {
            EncounterDps.LastRound?.SummaryTimer.Close();
            EncounterDps.Reset();
            return;
        }

        EncounterDps.Tick(SendDps);
    }

    private void SendDps(CoopSaveUpdate update) {
        if (_checkedMembers.Contains(update.TargetId) &&
            _playerData.TryGetValue(update.TargetId, out var player) && player.IsInLocalScene) {
            Send(update);
        }
    }
}
