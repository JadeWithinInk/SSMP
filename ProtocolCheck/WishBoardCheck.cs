extern alias production;

using SSMP.Game.Client.Save;
using UnityEngine;
using production::SSMP.Networking.Packet;
using Wire = production::SSMP.Networking.Packet.Data;
using Sync = production::SSMP.Game.Client.Save.WishBoardAvailability;

namespace ProtocolCheck;

internal static class WishBoardCheck {
    public static void Run() {
        CheckWire();
        var host = new CoopSave(0);
        var guest = new CoopSave(1);
        var wishes = Enumerable.Range(1, 9).Select(i => new FullQuestBase($"Q{i}")).ToArray();
        var own = new FullQuestBase("Courier") { IsAvailable = true };
        var rumour = new BasicQuestBase("Rumour");
        var board = new QuestBoardInteractable(own, rumour, wishes[0], wishes[0], wishes[1], wishes[2],
            wishes[3], wishes[4], wishes[5], wishes[6], wishes[7], wishes[8]);
        Require(!guest.ListBoard(board).Any(), "Solo board ignored vanilla cache");
        host.Connect(guest);
        guest.Connect(host);

        QuestManager.Quests = [.. wishes.Select(q => new FullQuestBase(q.name) { IsAvailable = q.name != "Q2" }),
            new BasicQuestBase("Rumour") { IsAvailable = true }, new FullQuestBase("Courier")];
        var hostQuests = QuestManager.Quests;
        host.BoardTick();
        var first = host.Sent.Dequeue();
        QuestManager.Quests = [own, rumour, .. wishes.AsEnumerable().Reverse()];
        wishes[1].IsAvailable = true;
        Require(guest.CanTake(wishes[1]), "Hostless server blocked a local wish");
        guest.ExpectBoardHost(host);
        Require(!guest.CanTake(wishes[1]) && guest.CanTake(own), "Guest bypassed host before first snapshot");
        guest.BoardPacket(new CoopSave(2), first);
        Require(!guest.CanTake(wishes[0]), "Accepted a non-member snapshot");
        guest.BoardPacket(host, first);
        guest.BoardTick();
        Require(guest.Sent.Count == 0 && guest.CanTake(wishes[0]) && !guest.CanTake(wishes[1]),
            "Guest eligibility overrode the off-scene host");
        Require(guest.ListBoard(board).SequenceEqual(["Courier", "Rumour", "Q1", "Q3", "Q4", "Q5"]),
            "Personal quest, rumour, board order, duplicate or six-slot limit");
        Require(board.boardQuests.Count == 6 && !board.questDisplayHidden && board.newQuestIndicator.AlphaSelf == 1 &&
            !board.questBoard.IsActionsBlocked, "Empty board did not regain badges or controls");

        board.questBoard.Open = true;
        hostQuests[0].IsAccepted = true;
        hostQuests[1].IsAvailable = true;
        QuestManager.Version++;
        host.BoardTick();
        var second = host.Sent.Dequeue();
        guest.BoardPacket(host, second);
        guest.BoardPacket(host, first);
        guest.BoardTick();
        Require(!guest.CanTake(wishes[0]) && guest.CanTake(wishes[1]) && board.questBoard.Updates == 1,
            "Stale selection, reordered snapshot or active board refresh");
        board.questBoard.Open = false;
        board.Talking = true;
        Time.unscaledTime += 2;
        guest.BoardTick();
        Require(board.questBoard.Updates == 1, "Interrupted turn-in");
        board.Talking = false;
        wishes[2].IsCompleted = true;
        wishes[3].IsAccepted = true;
        board.donateQuest = wishes[4];
        Time.unscaledTime += 2;
        guest.BoardTick();
        Require(board.boardQuests.Select(q => q.name).SequenceEqual(["Courier", "Rumour", "Q2", "Q6", "Q7", "Q8"]),
            "Did not refill after completion, acceptance or donation");
        Require(!guest.CanTake(wishes[2]) && !guest.CanTake(wishes[3]), "Reopened a locally finished or taken wish");
        host.BoardTick();
        Require(host.Sent.Count == 0, "Sent unchanged list");
        Time.unscaledTime += 11;
        host.BoardTick();
        Require(host.Sent.Dequeue().Sequence > second.Sequence, "Missing recovery snapshot");

        guest.ResetBoard(43);
        guest.BoardPacket(host, first);
        Require(!guest.CanTake(wishes[0]), "Old round survived reconnect");
        QuestManager.Quests = hostQuests;
        host.ResetBoard(43);
        hostQuests[0].IsAccepted = false;
        host.BoardTick();
        guest.BoardPacket(host, host.Sent.Dequeue());
        Require(guest.CanTake(wishes[0]), "Could not restore board after a new check");
        guest.ResetBoard(43);
        Require(!guest.CanTake(wishes[1]), "Shared wish leaked while restoring the world");
        host.ResetBoard(43);
        host.BoardTick();
        guest.BoardPacket(host, host.Sent.Dequeue());
        Require(guest.CanTake(wishes[1]), "Fresh snapshot after quick load was ignored");
        guest.LoseConnection();
        board.questBoard.GetAvailableQuestsFunc = () => [own, wishes[1]];
        guest.OpenBoard(board);
        Require(board.boardQuests.SequenceEqual([own, wishes[1]]), "Offline board kept host entries");
        Console.WriteLine("Wish boards: host availability, cross-room refresh, stale selections and rejoin passed.");
    }

    private static void CheckWire() {
        var host = new Sync(["B", "A"]);
        var guest = new Sync(["A", "B"]);
        var message = host.Capture(7, name => name == "B", false)!;
        var packet = new Packet();
        message.Copy().WriteData(packet);
        var read = new Wire.CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(read.Kind == Wire.CoopSaveUpdateKind.WishBoardAvailability && guest.Receive(7, read) &&
            guest.Available("A") == false && guest.Available("B") == true && guest.Available("unknown") == null,
            "Wire round trip changed eligibility");
        Require(!guest.Receive(7, read) && !new Sync(["A", "C"]).Receive(7, read), "Duplicate or mismatched catalog");
        read.Bytes = [];
        Require(!new Sync(["A", "B"]).Receive(7, read), "Truncated bitset");
    }

    private static void Require(bool pass, string message) {
        if (!pass) throw new InvalidOperationException(message);
    }
}
