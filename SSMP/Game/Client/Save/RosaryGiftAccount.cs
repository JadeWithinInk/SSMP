using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace SSMP.Game.Client.Save;

internal sealed class RosaryTransfer {
    public long Sequence { get; set; }
    public string RequestId { get; set; } = "";
    public int Amount { get; set; }
}

internal sealed class RosaryGiftWallet {
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public Dictionary<string, RosaryGiftAccount> Accounts { get; set; } = new();

    public static RosaryGiftWallet Load(string id, string snapshot) {
        var wallet = snapshot.Length == 0 ? new RosaryGiftWallet { Id = id } :
            JsonConvert.DeserializeObject<RosaryGiftWallet>(snapshot);
        if (wallet == null || !Guid.TryParseExact(wallet.Id, "N", out _) || wallet.Accounts == null) {
            throw new JsonException("Invalid rosary wallet");
        }
        return wallet;
    }

    public RosaryGiftAccount AccountOf(string peerKey) {
        if (!Accounts.TryGetValue(peerKey, out var account)) {
            account = new RosaryGiftAccount();
            Accounts.Add(peerKey, account);
        }
        return account;
    }
}

internal sealed class RosaryGiftAccount {
    public long SentSequence { get; set; }
    public long ReceivedSequence { get; set; }
    public RosaryTransfer? Pending { get; set; }

    public bool TryDebit(int amount, int wallet) {
        if (Pending != null || amount <= 0 || amount > wallet || SentSequence == long.MaxValue) {
            return false;
        }

        Pending = new RosaryTransfer {
            Sequence = ++SentSequence, RequestId = Guid.NewGuid().ToString("N"), Amount = amount
        };
        return true;
    }

    public bool TryCredit(RosaryTransfer transfer, int wallet, int cap) {
        if (transfer.Sequence <= 0 || transfer.Sequence - 1 != ReceivedSequence ||
            !Guid.TryParseExact(transfer.RequestId, "N", out _) ||
            transfer.Amount <= 0 || wallet < 0 || transfer.Amount > (long) cap - wallet) {
            return false;
        }

        ReceivedSequence = transfer.Sequence;
        return true;
    }

    public bool Acknowledge(string id, long sequence) {
        if (Pending == null || Pending.RequestId != id || Pending.Sequence != sequence) {
            return false;
        }
        Pending = null;
        return true;
    }
}
