extern alias production;

using Newtonsoft.Json;
using production::SSMP.Game.Client.Save;

namespace ProtocolCheck;

internal static class RosaryGiftCheck {
    public static void Run() {
        CheckGift();
        CheckLimits();
        CheckReconnect();
        CheckOldWallet();
        Console.WriteLine("Rosary gifts passed: direct transfer, isolation, limits, retry, reconnect and legacy pending transfers.");
    }

    private static void CheckGift() {
        var sender = new RosaryGiftWallet();
        var recipient = new RosaryGiftWallet();
        var outgoing = sender.AccountOf(recipient.Id);
        var incoming = recipient.AccountOf(sender.Id);
        Expect(outgoing.TryDebit(40, 85), "The sender should be able to give 40 of 85 rosaries.");
        var first = outgoing.Pending!;
        Expect(!outgoing.TryDebit(40, 45), "A repeated confirmation must not debit twice.");
        Expect(incoming.TryCredit(first, 60, 100), "The recipient needs no request and can receive up to the cap.");
        Expect(!incoming.TryCredit(first, 0, 100), "Spending cannot make a replay creditable.");
        Expect(!outgoing.Acknowledge(Guid.NewGuid().ToString("N"), first.Sequence), "Receipt for another gift.");
        Expect(!outgoing.Acknowledge(first.RequestId, first.Sequence + 1), "Receipt for another sequence.");
        Expect(sender.AccountOf("another").TryDebit(1, 45), "Another teammate has an independent account.");
        Expect(outgoing.Acknowledge(first.RequestId, first.Sequence), "Matching receipt should stop retries.");
        Expect(outgoing.TryDebit(15, 45), "A second gift should be possible after delivery.");
        var next = outgoing.Pending!;
        Expect(next.Sequence == 2 && next.RequestId != first.RequestId, "Each gift needs a fresh identity.");
        Expect(!outgoing.Acknowledge(first.RequestId, first.Sequence), "An old receipt must not cancel a second gift.");
        Expect(incoming.TryCredit(next, 80, 100), "A second gift should arrive without a repayment.");
        Expect(incoming.TryDebit(70, 95) && outgoing.TryCredit(incoming.Pending!, 30, 100),
            "The recipient can give independently in the opposite direction.");
    }

    private static void CheckLimits() {
        var sender = new RosaryGiftAccount();
        var recipient = new RosaryGiftAccount();
        foreach (var amount in new[] { 0, -1, int.MinValue, 21, int.MaxValue }) {
            Expect(!sender.TryDebit(amount, 20), "Invalid amount debited.");
        }
        Expect(sender.SentSequence == 0 && sender.TryDebit(20, 20), "Spend exactly the loose balance.");
        var gift = sender.Pending!;
        Expect(!recipient.TryCredit(new RosaryTransfer { Sequence = 1, Amount = 20 }, 0, 100), "Missing gift id.");
        foreach (var amount in new[] { 0, -1, int.MinValue }) {
            Expect(!recipient.TryCredit(new RosaryTransfer { Sequence = 1, RequestId = gift.RequestId, Amount = amount }, 0, 100),
                "Invalid amount credited.");
        }
        foreach (var sequence in new[] { 0L, 2L, long.MinValue }) {
            Expect(!recipient.TryCredit(new RosaryTransfer { Sequence = sequence, RequestId = gift.RequestId, Amount = 20 }, 0, 100),
                "Invalid or out-of-order delivery.");
        }
        Expect(!recipient.TryCredit(gift, int.MaxValue - 1, int.MaxValue), "Credit must not overflow the wallet.");
        Expect(!recipient.TryCredit(gift, 81, 100) && recipient.ReceivedSequence == 0, "Do not partially credit.");
        Expect(recipient.TryCredit(gift, 80, 100), "The gift should arrive once room is available.");
        Expect(!new RosaryGiftAccount { SentSequence = long.MaxValue }.TryDebit(1, 20), "Do not wrap sequences.");
    }

    private static void CheckReconnect() {
        var sender = new RosaryGiftWallet();
        var marker = JsonConvert.DeserializeObject<CoopSaveMarker>("{}")!;
        var recipientId = RosaryGiftWallet.Load(marker.GiftWalletId, "").Id;
        marker = JsonConvert.DeserializeObject<CoopSaveMarker>(JsonConvert.SerializeObject(marker))!;
        var recipient = RosaryGiftWallet.Load(marker.GiftWalletId, "");
        Expect(RosaryGiftWallet.Load(marker.CopyForNewSlot().GiftWalletId, "").Id != recipientId,
            "A copied slot must not receive the original slot's gifts.");
        Expect(recipient.Id == recipientId, "The recipient identity must survive even before the first credit.");
        Expect(sender.AccountOf(recipient.Id).TryDebit(40, 85), "Create an outgoing gift.");
        sender = Reload(sender);
        var outgoing = sender.AccountOf(recipient.Id);
        var gift = outgoing.Pending ?? throw new InvalidOperationException("Disconnected sender lost the gift.");
        Expect(recipient.AccountOf(sender.Id).TryCredit(gift, 60, 999), "Reconnect must deliver the gift.");
        recipient = Reload(recipient);
        var received = recipient.AccountOf(sender.Id);
        Expect(!received.TryCredit(gift, 100, 999), "A lost receipt and reload must not duplicate credit.");
        Expect(outgoing.Acknowledge(gift.RequestId, received.ReceivedSequence), "A retry should release the pending gift.");
        Expect(Reload(sender).AccountOf(recipient.Id).Pending == null, "A settled gift must stay settled.");
    }

    private static void CheckOldWallet() {
        const string id = "abcabcabcabcabcabcabcabcabcabcab";
        const string request = "d2b4998bc2a4483ba8c607d08afcb055";
        const string legacy = """
            {"Id":"abcabcabcabcabcabcabcabcabcabcab","Accounts":{"ally/slot":{
              "Name":"Amy","Owed":55,"OwedToYou":22,"SentSequence":7,"ReceivedSequence":3,
              "Authorizations":{"old":12},"FundedRequests":["past"],
              "Pending":{"RequestId":"d2b4998bc2a4483ba8c607d08afcb055","Sequence":7,"Amount":5,"Repayment":true}
            }}}
            """;
        var wallet = Reload(RosaryGiftWallet.Load(Guid.NewGuid().ToString("N"), legacy));
        var account = wallet.AccountOf("ally/slot");
        var json = JsonConvert.SerializeObject(wallet);
        Expect(wallet.Id == id && account.ReceivedSequence == 3 && account.SentSequence == 7,
            "Never reset the old wallet or receipt sequence.");
        Expect(!json.Contains("Owed") && !json.Contains("Authorizations") && !json.Contains("FundedRequests") &&
            !json.Contains("Repayment"), "No loan or debt metadata should be written.");
        var transfer = account.Pending!;
        Expect(transfer.Amount == 5 && transfer.RequestId == request && transfer.Sequence == 7,
            "Already debited rosaries must survive the upgrade.");
        var other = new RosaryGiftAccount { ReceivedSequence = 6 };
        Expect(other.TryCredit(transfer, 0, 100) && !other.TryCredit(transfer, 0, 100), "Deliver old transfers only once.");
        Expect(account.Acknowledge(request, 7) && account.TryDebit(99, 100) && account.Pending!.Sequence == 8,
            "The old debt must not restrict a new gift.");
    }

    private static RosaryGiftWallet Reload(RosaryGiftWallet wallet) =>
        RosaryGiftWallet.Load(Guid.NewGuid().ToString("N"), JsonConvert.SerializeObject(wallet));

    private static void Expect(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
