using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal static class RescueReport {
    internal static bool IsEarlier(CoopSaveUpdate update, ulong current, System.Predicate<ushort> belongsToPlayer) {
        if (update.Part != 1 || update.Names.Count != update.Amounts.Count) return false;

        var firstKey = (current >> 32 << 32) + 1;
        var earlier = false;
        for (var i = 0; i < update.Names.Count; i++) {
            var id = update.Amounts[i];
            if (id is < 0 or >= ushort.MaxValue || !belongsToPlayer((ushort) id) ||
                !ulong.TryParse(update.Names[i], NumberStyles.None, CultureInfo.InvariantCulture, out var key)) continue;
            if (key == current) return false;
            earlier |= key >= firstKey && key < current;
        }

        return earlier;
    }
}

internal partial class CoopSave {
    /// <summary>
    /// The last member who could have pulled this player up died while this player was waiting, so the wait ends and
    /// this player goes to their bench as well.
    /// </summary>
    /// <param name="player">The player the update came from.</param>
    /// <param name="update">The death report, with the current rescue keys when it confirms a wipe.</param>
    private void OnRescueLost(ClientPlayerData player, CoopSaveUpdate update) {
        if (_rescue is not { Outcome: RescueOutcome.Waiting } rescue || !_checkedMembers.Contains(player.Id)) {
            return;
        }

        if (rescue.SteelTeam is { } team) {
            if (update.Part == 1 && team.ConfirmsWipe(rescue.Key, GetCheckedMembers().ConvertAll(member => member.Id),
                player.Id, update.Amounts, update.Names)) {
                EndSteelRescue(rescue, player.Username, update);
            }

            return;
        }

        if (RescueReport.IsEarlier(update, rescue.Key, id => !_playerData.ContainsKey(id))) {
            Logger.Info($"Ignoring an old loss from {player.Username} during rescue {rescue.Key}");
            return;
        }

        // Their game saw nobody else on their feet, but this one may know of a member that theirs did not, like one
        // whose save it had not checked yet. With two players there is never anyone else.
        if (GetStandingMembers().Find(member => member.Id != player.Id) is { } standing) {
            Logger.Info($"{player.Username} died as well, but {standing.Username} is still standing, so the wait goes on");
            return;
        }

        EndWaitEveryoneDown(rescue, player.Username);

        // Said on as the death of this player plays out now as well, which is how the server knows that this game is
        // out of the room it died in too, as the game of the one who said it first is (ServerManager.MarkDiedForGood)
        Logger.Info($"Telling {GetCheckedNames()} that nobody is coming, because this player dies as well");
        SendToMembers(NobodyIsComing(rescue.Lethal));
    }

    /// <summary>
    /// The word that nobody is coming, of the room the local player dies in: by the room and the count of the rooms
    /// this game came into, which the server takes it of only (ServerManager.OnCoopSaveUpdate).
    /// </summary>
    private CoopSaveUpdate NobodyIsComing(bool lethal = false) {
        var fallen = lethal ? _waitingMembers.Where(pair => pair.Value.Lethal).ToList() : [];
        return new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.RescueLost,
            Scene = SceneUtil.GetCurrentSceneName(),
            Sequence = ClientManager.RoomsEntered,
            Part = (ushort) (lethal ? 1 : 0),
            Amounts = fallen.Select(pair => (int) pair.Key).ToList(),
            Names = fallen.Select(pair => SteelRescueTeam.KeyText(pair.Value.Key)).ToList()
        };
    }

    /// <summary>
    /// The members the saves were checked with who are on their feet as far as this game knows, wherever they are: not
    /// lying in a cocoon waiting to be pulled up.
    /// </summary>
    private List<ClientPlayerData> GetStandingMembers() {
        return GetCheckedMembers().FindAll(member => !_waitingMembers.ContainsKey(member.Id));
    }

    /// <summary>
    /// Whether every member the saves were checked with is lying in a cocoon waiting to be pulled up, which with the
    /// local player down as well is everyone down.
    /// </summary>
    private bool IsEveryoneElseDown() {
        var members = GetCheckedMembers();
        return members.Count > 0 && members.TrueForAll(member => _waitingMembers.ContainsKey(member.Id));
    }
}
