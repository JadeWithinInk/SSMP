using System;
using System.Collections.Generic;
using System.Reflection;
using MonoMod.RuntimeDetour;
using SSMP.Networking.Packet.Data;
using NativeManager = global::GameManager;

namespace SSMP.Game.Client.Save;

internal static class RematchTraffic {
    internal static bool Blocks(BossRoomUpdateKind kind) => kind is BossRoomUpdateKind.RecordSet or
        BossRoomUpdateKind.DebugCommand or BossRoomUpdateKind.HeartEndRecord or BossRoomUpdateKind.HeartEndText or
        BossRoomUpdateKind.TalkStoryPaid or BossRoomUpdateKind.TalkStoryPlayed;

    internal static bool Allows(CoopSaveUpdateKind kind) => kind is
        CoopSaveUpdateKind.QuickSession or CoopSaveUpdateKind.OwnCreature or CoopSaveUpdateKind.RoomVisit or
        CoopSaveUpdateKind.MachineRound or CoopSaveUpdateKind.MachineBeat or CoopSaveUpdateKind.MachinePart or
        CoopSaveUpdateKind.MachineStop or CoopSaveUpdateKind.MachineGo or CoopSaveUpdateKind.RoomClocks or
        CoopSaveUpdateKind.StartPick or CoopSaveUpdateKind.RoomPick or CoopSaveUpdateKind.SkillSeeds or
        CoopSaveUpdateKind.RescueOffer or CoopSaveUpdateKind.RescueHit or CoopSaveUpdateKind.RescueEnd or
        CoopSaveUpdateKind.RescueStoodUp or CoopSaveUpdateKind.EncounterDps or CoopSaveUpdateKind.TeammateVitals or
        CoopSaveUpdateKind.CoopAid or CoopSaveUpdateKind.CoopGuard or CoopSaveUpdateKind.SilkSnare or
        CoopSaveUpdateKind.PerfectParry or CoopSaveUpdateKind.SilkCombo;
}

internal partial class CoopSave {
    private readonly List<Hook> _rematchGuards = [];
    private bool _missingRematchGuard;
    internal Func<bool>? RematchDropsGuarded { get; set; }

    private bool RematchSideEffectsGuarded => !_missingRematchGuard && _rematchGuards.Count > 0 &&
        _clearSaveHook != null && _journalKillHook != null && _deathJournalHook != null &&
        _completeJournalHook != null && _completeJournalV2Hook != null && RematchDropsGuarded?.Invoke() == true;

    private void AddRematchGuard(MethodInfo? method, Delegate detour) {
        if (CreateHook(method, detour) is { } hook) _rematchGuards.Add(hook);
        else _missingRematchGuard = true;
    }

    private void RegisterRematchGuards() {
        RematchRewards.Register(() => RematchProtected, AddRematchGuard);
        var achievements = typeof(AchievementHandler);
        foreach (var name in new[] { "AwardAchievementToPlayer", "QueueAchievement" }) {
            AddRematchGuard(achievements.GetMethod(name, InstanceFlags, null, [typeof(string)], null),
                (Action<AchievementHandler, string> orig, AchievementHandler self, string key) => {
                    if (!RematchProtected) orig(self, key);
                });
        }
        foreach (var name in new[] { "UpdateAchievementProgress", "QueueAchievementProgress" }) {
            AddRematchGuard(achievements.GetMethod(name, InstanceFlags, null, [typeof(string), typeof(int), typeof(int)], null),
                (Action<AchievementHandler, string, int, int> orig, AchievementHandler self, string key, int value, int max) => {
                    if (!RematchProtected) orig(self, key, value, max);
                });
        }

        var manager = typeof(NativeManager);
        AddRematchGuard(manager.GetMethod("AwardQueuedAchievements", InstanceFlags, null, [typeof(float)], null),
            (Action<NativeManager, float> orig, NativeManager self, float delay) => {
                if (!RematchProtected) orig(self, delay);
            });
        AddRematchGuard(manager.GetMethod("AwardQueuedAchievements", InstanceFlags, null, Type.EmptyTypes, null),
            (Action<NativeManager> orig, NativeManager self) => {
                if (!RematchProtected) orig(self);
            });
        AddRematchGuard(manager.GetMethod("QueuedMenuStyleUnlock", InstanceFlags, null, [typeof(string)], null),
            (Action<NativeManager, string> orig, NativeManager self, string key) => {
                if (!RematchProtected) orig(self, key);
            });
        AddRematchGuard(typeof(MenuStyleUnlock).GetMethod("Unlock", StaticFlags, null, [typeof(string), typeof(bool)], null),
            (Action<string, bool> orig, string key, bool show) => {
                if (!RematchProtected) orig(key, show);
            });
        AddRematchGuard(typeof(QuestTargetCounter).GetMethod("Increment", InstanceFlags, null, Type.EmptyTypes, null),
            (Action<QuestTargetCounter> orig, QuestTargetCounter self) => {
                if (!RematchProtected) orig(self);
            });
        AddRematchGuard(typeof(FullQuestBase).GetMethod("SilentlyComplete", InstanceFlags, null, Type.EmptyTypes, null),
            (Action<FullQuestBase> orig, FullQuestBase self) => {
                if (!RematchProtected) orig(self);
            });
    }
}
