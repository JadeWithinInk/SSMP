using System;
using SSMP.Networking.Packet.Data;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private BossWishDrops? _bossWishDrops;

    private BossWishDrops? GetBossWishDrops() {
        if (_bossWishDrops == null && GetHostSyncData() is { } rules) {
            _bossWishDrops = new BossWishDrops(rules);
        }
        return _bossWishDrops;
    }

    private void OnBossWishDrops(ClientPlayerData player, CoopSaveUpdate update) {
        if (GetCurrentMarker() is not { } marker || !IsMember(player, marker) || !IsFromMemberInSave(player)) return;
        GetBossWishDrops()?.Receive(_checkKey, update.Key, update.Names);
    }

    private void UpdateBossWishDrops() {
        try {
            if (_netClient.UpdateManager.RestoringQuickWorld || GetBossWishDrops() is not { } drops ||
                !drops.NeedsUpdate(CollectableItemManager.Version) || CollectableItemManager.IsInHiddenMode()) return;

            var names = drops.Reconcile(CollectableItemManager.Version,
                name => PlayerData.instance.Collectables.GetData(name).Amount > 0,
                BossWishCompleted, PlayerData.instance.GourmandGivenEgg, GiveBossWishDrop);
            if (names == null) return;
            SendToMembers(new CoopSaveUpdate { Kind = CoopSaveUpdateKind.BossWishDrops, Key = _checkKey, Names = names });
            Logger.Info($"Shared boss wish drops: {string.Join(", ", names)}");
        } catch (Exception e) {
            LogWishError(e);
        }
    }

    private static bool BossWishCompleted(string name) {
        var wish = PlayerData.instance.QuestCompletionData.GetData(name);
        return wish.IsCompleted || wish.WasEverCompleted;
    }

    private void OnCollectBossWishDrop(
        Action<CollectableItem, int, bool> orig, CollectableItem item, int amount, bool showPopup
    ) {
        if (RematchProtected && amount > 0) return;
        if (amount > 0 && _bossWishDrops is { } drops && drops.IsDrop(item.name)) {
            var saved = PlayerData.instance.Collectables.GetData(item.name);
            if (!drops.CanCollect(item.name, saved.Amount, saved.AmountWhileHidden, BossWishCompleted,
                    PlayerData.instance.GourmandGivenEgg)) return;
            amount = 1;
        }
        orig(item, amount, showPopup);
    }

    private static bool GiveBossWishDrop(string name) {
        var item = CollectableItemManager.GetItemByName(name);
        if (item == null) return false;
        item.Collect(1, false);
        var flag = name switch {
            "Pickled Roach Egg" => "gotPickledRoachEgg",
            "Broodmother Remains" => "broodMotherEyeCollected",
            "Giant Gull Remains" => "collectedGiantGullRemains",
            _ => null
        };
        var data = PlayerData.instance;
        if (item.CollectedAmount == 0 && flag == "collectedGiantGullRemains" && data.GetBool(flag)) {
            CollectableItemManager.AddItem(item, 1);
        }
        if (item.CollectedAmount == 0) {
            Logger.Warn($"Could not collect shared boss wish drop '{name}'");
            return false;
        }
        if (flag != null && !data.GetBool(flag)) data.SetBool(flag, true);
        Logger.Info($"Received shared boss wish drop '{name}'");
        return true;
    }
}
