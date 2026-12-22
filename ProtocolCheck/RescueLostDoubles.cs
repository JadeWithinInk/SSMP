using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private static class ClientManager {
        internal const uint RoomsEntered = 1;
    }

    private enum RescueOutcome { Waiting, Ended }
    private sealed record PendingRescue(ulong Key, bool Lethal, SteelRescueTeam? SteelTeam) {
        internal RescueOutcome Outcome { get; set; }
    }

    private sealed record WaitingMember(ulong Key, bool Lethal);
    private readonly Dictionary<ushort, WaitingMember> _waitingMembers = new();
    private PendingRescue? _rescue;

    internal bool RescueEnded => _rescue?.Outcome == RescueOutcome.Ended;
    internal bool AllOthersDown => IsEveryoneElseDown();
    internal void WaitForRescue(ulong key, bool lethal = true, bool steel = false) =>
        _rescue = new(key, lethal, steel ? new SteelRescueTeam(_checkedMembers) : null);
    internal void SeeOffer(CoopSave member, ulong key, bool lethal = true) =>
        _waitingMembers[member.Self.Id] = new(key, lethal);
    internal CoopSaveUpdate ReportLoss(bool lethal = true) => NobodyIsComing(lethal);
    internal void ReceiveLoss(CoopSave sender, CoopSaveUpdate update) => OnRescueLost(sender.Self, update);

    private List<ClientPlayerData> GetCheckedMembers() =>
        _playerData.Values.Where(member => _checkedMembers.Contains(member.Id)).ToList();
    private void EndWaitEveryoneDown(PendingRescue rescue, string name) => rescue.Outcome = RescueOutcome.Ended;
    private void EndSteelRescue(PendingRescue rescue, string name, CoopSaveUpdate update) =>
        EndWaitEveryoneDown(rescue, name);
}
