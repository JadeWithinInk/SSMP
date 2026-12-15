using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal sealed record GiftPeer(string Key, string Name, bool Pending);

internal partial class CoopSave {
    private enum GiftMessage : ushort { Hello, HelloReply, Transfer, Receipt }
    private sealed record GiftLink(ushort PlayerId, string PeerKey, string Name, string Session);

    private static readonly FieldInfo? CurrencyQueuedField = typeof(CurrencyManager).GetField("updateQueued", StaticFlags);
    private static readonly FieldInfo? SaveTaskField = typeof(SaveDataUtility).GetField("_runningSaveTask", StaticFlags);
    private readonly Dictionary<ushort, GiftLink> _giftLinks = new();
    private readonly Dictionary<ushort, string> _giftHelloChallenges = new();
    private readonly HashSet<string> _deferredGiftNotices = new();
    private RosaryGiftWallet? _giftWallet;
    private SceneData? _giftScenes;
    private string _giftScene = "";
    private string _giftSnapshot = "";
    private string _giftSession = NewGiftId();
    private int _giftRevision;
    private int _savedGiftRevision;
    private bool _savingGift;
    private bool _giftExchangeActive;
    private bool _giftRetryNeeded;
    private bool _giftSaveFailureTold;
    private float _nextGiftSave;
    private float _nextGiftExchange;

    public int LooseRosaries => PlayerData.instance?.geo ?? 0;
    public IReadOnlyList<GiftPeer> GiftPeers {
        get {
            var links = _giftLinks.Values.Where(link => _checkedMembers.Contains(link.PlayerId)).ToList();
            return links.Select(link => new GiftPeer(link.PeerKey,
                    links.Count(other => other.Name == link.Name) > 1 ? $"{link.Name} (#{link.PlayerId})" : link.Name,
                    _giftWallet != null && _giftWallet.Accounts.TryGetValue(link.PeerKey, out var account) && account.Pending != null))
                .OrderBy(peer => peer.Name).ToList();
        }
    }

    private static string NewGiftId() => Guid.NewGuid().ToString("N");
    private static bool IsGiftId(string id) => Guid.TryParseExact(id, "N", out _);
    private static string GiftOffline => Lang.Pick("This partner is no longer in this save.", "这位队友已离开此存档。");
    private static string GiftBusy => Lang.Pick("A transfer is settling. Please try again shortly.", "上一笔念珠正在结算，请稍后再试。");
    private static string GiftSaveDisabled => Lang.Pick("Rosary transfers require saving to be enabled.", "需要开启游戏存档才能赠送念珠。");
    private static bool CurrencyIsSettling => CurrencyQueuedField?.GetValue(null) is not false ||
        SaveTaskField == null || SaveTaskField.GetValue(null) != null;
    private static bool CanSaveGifts => CheatManager.AllowSaving && !DemoHelper.IsDemoMode &&
        global::GameManager.instance?.gameConfig is { disableSaveGame: false };

    private GiftLink? FindGiftLink(string key) => _giftLinks.Values.FirstOrDefault(link =>
        link.PeerKey == key && _checkedMembers.Contains(link.PlayerId) && IsGiftWalletCurrent());

    private bool IsGiftWalletCurrent() => _giftWallet != null && ReferenceEquals(_giftScenes, SceneData.instance) &&
        global::GameManager.instance?.profileID == _sessionSlot && GetCurrentMarker() != null;

    public void BeginGiftExchange() {
        if (_giftExchangeActive || !IsGiftWalletCurrent() || !CanSaveGifts || _checkedMembers.Count == 0) return;
        _giftExchangeActive = true;
        // A session can reset without replacing its live SceneData, even during an unfinished save.
        if (_giftSnapshot.Length != 0) _giftRevision++;
        _nextGiftExchange = 0;
    }

    public string? GiftRosaries(string peerKey, int amount) {
        if (FindGiftLink(peerKey) is not { } link) return GiftOffline;
        if (!CanSaveGifts) return GiftSaveDisabled;
        if (CurrencyIsSettling || QuickBusy || SteelPending || _savingGift || _savedGiftRevision != _giftRevision) return GiftBusy;
        if (amount <= 0 || LooseRosaries < amount) {
            return Lang.Pick("You don't have enough loose rosaries.", "身上的散装念珠不足。");
        }
        if (!_giftWallet!.AccountOf(link.PeerKey).TryDebit(amount, LooseRosaries)) return GiftBusy;
        ChangeGiftPurse(-amount);
        RecordGiftWallet();
        return null;
    }

    private static void ChangeGiftPurse(int delta) {
        // ChangeCurrency queues until LateUpdate. The wallet and its receipt must enter the same save.
        var pd = PlayerData.instance;
        try {
            CurrencyCounter.RefreshStartCount(CurrencyType.Money);
        } catch (Exception ex) {
            Logger.Warn($"Could not refresh the rosary counter: {ex.Message}");
        }
        if (delta > 0) pd.AddGeo(delta);
        else pd.TakeGeo(-delta);
        try {
            if (delta > 0) CurrencyCounter.Add(delta, CurrencyType.Money);
            else CurrencyCounter.Take(-delta, CurrencyType.Money);
        } catch (Exception ex) {
            Logger.Warn($"Could not show the rosary counter: {ex.Message}");
        }
    }

    private void ResetGiftConnections() {
        _giftLinks.Clear();
        _giftHelloChallenges.Clear();
        _deferredGiftNotices.Clear();
        _giftSession = NewGiftId();
        _nextGiftExchange = 0;
    }

    private void ForgetGiftPeer(ushort id) {
        _giftHelloChallenges.Remove(id);
        _giftLinks.Remove(id);
    }

    private void ResetGiftWallet() {
        ResetGiftConnections();
        _giftWallet = null;
        _giftScenes = null;
        _giftSnapshot = "";
        _giftRevision = _savedGiftRevision = 0;
        _savingGift = false;
        _giftExchangeActive = _giftRetryNeeded = false;
        _giftSaveFailureTold = false;
        _nextGiftSave = 0;
    }

    private void LoadGiftWallet() {
        ResetGiftWallet();
        _giftScenes = SceneData.instance;
        _giftScene = "SSMP.RosaryLoans." + LocalKey + "." + _sessionSlot;
        _giftScenes.PersistentInts.Mutate(item => {
            if (item.SceneName == _giftScene) _giftSnapshot = item.ID;
        });
        _giftWallet = _giftSnapshot.Length == 0 ? new RosaryGiftWallet() :
            JsonConvert.DeserializeObject<RosaryGiftWallet>(_giftSnapshot) ?? throw new JsonException("Empty rosary ledger");
        _giftRetryNeeded = _giftWallet.Accounts.Values.Any(account => account.Pending != null);
    }

    private void RecordGiftWallet() {
        var snapshot = JsonConvert.SerializeObject(_giftWallet);
        if (snapshot == _giftSnapshot) return;
        var ints = _giftScenes!.PersistentInts;
        ints.SetValue(new PersistentItemData<int> { SceneName = _giftScene, ID = snapshot, Value = 1 });
        if (_giftSnapshot.Length != 0) ints.Remove(_giftScene, _giftSnapshot);
        _giftSnapshot = snapshot;
        _giftRevision++;
        _nextGiftExchange = 0;
    }

    private void SaveGiftWallet() {
        if (_savingGift || !CanSaveGifts || Time.unscaledTime < _nextGiftSave) return;
        _savingGift = true;
        var wallet = _giftWallet;
        var revision = _giftRevision;
        void Finished(bool saved) {
            if (!ReferenceEquals(wallet, _giftWallet)) return;
            _savingGift = false;
            if (saved) {
                _savedGiftRevision = revision;
                _giftSaveFailureTold = false;
                _nextGiftExchange = 0;
            } else {
                _nextGiftSave = Time.unscaledTime + 3;
                if (!_giftSaveFailureTold) {
                    _giftSaveFailureTold = true;
                    Chat(Lang.Pick("Couldn't save the rosary transfer. Retrying.", "念珠赠送记录保存失败，正在重试。"));
                }
            }
        }
        try {
            global::GameManager.instance.SaveGame(Finished);
        } catch (Exception ex) {
            Finished(false);
            Logger.Error($"Could not save the rosary ledger: {ex}");
        }
    }

    private void UpdateRosaryGifts() {
        if (_sessionSlot <= 0 || SceneData.instance == null || GetCurrentMarker() == null ||
            QuickBusy || SteelPending) return;
        if (!ReferenceEquals(_giftScenes, SceneData.instance)) LoadGiftWallet();
        if (!_giftExchangeActive && _giftRetryNeeded) BeginGiftExchange();
        if (_giftWallet == null || !_giftExchangeActive) return;
        if (_giftSnapshot.Length == 0) RecordGiftWallet();
        if (_savedGiftRevision != _giftRevision) {
            if (!CurrencyIsSettling) SaveGiftWallet();
            return;
        }
        if (Time.unscaledTime < _nextGiftExchange) return;
        _nextGiftExchange = Time.unscaledTime + 2;
        foreach (var player in GetCheckedMembers()) {
            if (player.SaveKey.Length == 0) continue;
            if (!_giftLinks.TryGetValue(player.Id, out var link)) {
                SendGiftHello(player.Id, "");
                continue;
            }
            if (_giftWallet.Accounts.TryGetValue(link.PeerKey, out var account) && account.Pending is { } transfer) {
                SendGift(link, GiftMessage.Transfer, transfer.RequestId, transfer.Sequence, transfer.Amount);
            }
        }
    }

    private void SendGiftHello(ushort id, string replyingTo, string challenge = "") {
        if (replyingTo.Length == 0 && !_giftHelloChallenges.TryGetValue(id, out challenge)) {
            _giftHelloChallenges[id] = challenge = NewGiftId();
        }
        Send(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.RosaryGift, TargetId = id,
            Part = (ushort) (replyingTo.Length == 0 ? GiftMessage.Hello : GiftMessage.HelloReply),
            Scene = _giftWallet!.Id, ObjectPath = _giftSession, FsmName = replyingTo, StateName = challenge
        });
    }

    private void SendGift(GiftLink link, GiftMessage kind, string id, long sequence, int amount = 0) {
        Send(new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.RosaryGift, TargetId = link.PlayerId, Part = (ushort) kind,
            Scene = _giftWallet!.Id, ObjectPath = _giftSession, FsmName = link.Session,
            PartnerKey = link.PeerKey, StateName = id, Amounts = [amount], Sequence = (ulong) sequence
        });
    }

    private void ReceiveGiftUpdate(ClientPlayerData player, CoopSaveUpdate update) {
        if (!_checkedMembers.Contains(player.Id) || player.SaveKey.Length == 0 || !IsGiftWalletCurrent() ||
            !IsGiftId(update.Scene) || !IsGiftId(update.ObjectPath)) return;
        var kind = (GiftMessage) update.Part;
        if (kind == GiftMessage.Hello) {
            if (!IsGiftId(update.StateName)) return;
            BeginGiftExchange();
            if (!_giftExchangeActive || _giftSnapshot.Length == 0 || _savedGiftRevision != _giftRevision) return;
            if (_giftLinks.TryGetValue(player.Id, out var existing) && existing.Session != update.ObjectPath) {
                SendGiftHello(player.Id, "");
            }
            SendGiftHello(player.Id, update.ObjectPath, update.StateName);
            return;
        }
        if (update.FsmName != _giftSession) return;
        var peerKey = player.SaveKey + "/" + update.Scene;
        if (kind == GiftMessage.HelloReply) {
            if (!_giftHelloChallenges.TryGetValue(player.Id, out var challenge) || update.StateName != challenge) return;
            _giftHelloChallenges.Remove(player.Id);
            if (!_giftLinks.TryGetValue(player.Id, out var old) || old.PeerKey != peerKey || old.Session != update.ObjectPath) {
                ForgetGiftPeer(player.Id);
                _giftLinks[player.Id] = new GiftLink(player.Id, peerKey, player.Username, update.ObjectPath);
                _nextGiftExchange = 0;
            }
            return;
        }
        if (!_giftLinks.TryGetValue(player.Id, out var link) || link.PeerKey != peerKey ||
            update.ObjectPath != link.Session || update.PartnerKey != LocalKey + "/" + _giftWallet!.Id ||
            update.Amounts.Count != 1 || !IsGiftId(update.StateName) || update.Sequence is 0 or > long.MaxValue ||
            QuickBusy || SteelPending || kind is not (GiftMessage.Transfer or GiftMessage.Receipt)) return;
        var amount = update.Amounts[0];
        var id = update.StateName;
        var sequence = (long) update.Sequence;
        var account = _giftWallet.AccountOf(peerKey);
        if (kind == GiftMessage.Transfer) {
            ReceiveGiftTransfer(link, account, new RosaryTransfer { RequestId = id, Amount = amount, Sequence = sequence });
        } else if (!_savingGift && !CurrencyIsSettling && account.Acknowledge(id, sequence)) {
            RecordGiftWallet();
            Chat(Lang.Pick($"{link.Name} received your rosaries.", $"{link.Name} 已收到你赠送的念珠。"));
        }
    }

    private void ReceiveGiftTransfer(GiftLink link, RosaryGiftAccount account, RosaryTransfer transfer) {
        if (transfer.Sequence <= 0 || transfer.Amount <= 0) return;
        if (transfer.Sequence <= account.ReceivedSequence) {
            if (_giftRevision == _savedGiftRevision) {
                SendGift(link, GiftMessage.Receipt, transfer.RequestId, sequence: transfer.Sequence);
            }
            return;
        }
        if (!CanSaveGifts || _savingGift || CurrencyIsSettling) return;
        var cap = GlobalSettings.Gameplay.GetCurrencyCap(CurrencyType.Money);
        if (!account.TryCredit(transfer, LooseRosaries, cap)) {
            if (transfer.Amount > cap - LooseRosaries && _deferredGiftNotices.Add(link.PeerKey)) {
                Chat(Lang.Pick("Make room in your purse to receive the pending rosaries.", "身上的念珠已接近上限，腾出空间后会自动到账。"));
            }
            return;
        }
        ChangeGiftPurse(transfer.Amount);
        _deferredGiftNotices.Remove(link.PeerKey);
        RecordGiftWallet();
        Chat(Lang.Pick($"{link.Name} gave you {transfer.Amount} rosaries.", $"收到了 {link.Name} 赠送的 {transfer.Amount} 枚念珠。"));
    }
}
