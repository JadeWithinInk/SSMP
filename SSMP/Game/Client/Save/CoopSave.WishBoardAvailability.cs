using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SSMP.Networking.Packet.Data;
using TeamCherry.NestedFadeGroup;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private static readonly FieldInfo? BoardAvailableField =
        typeof(QuestItemBoard).GetField("availableQuests", InstanceFlags);
    private static readonly FieldInfo? BoardBadgesField =
        typeof(QuestBoardInteractable).GetField("boardQuests", InstanceFlags);
    private static readonly FieldInfo? BoardIndicatorField =
        typeof(QuestBoardInteractable).GetField("newQuestIndicator", InstanceFlags);
    private static readonly FieldInfo? BoardHiddenField =
        typeof(QuestBoardInteractable).GetField("questDisplayHidden", InstanceFlags);
    private static readonly MethodInfo? SetupBoardMethod =
        typeof(QuestBoardInteractable).GetMethod("SetupQuestDisplay", InstanceFlags);

    private readonly HashSet<QuestBoardInteractable> _wishBoards = [];
    private readonly HashSet<QuestBoardInteractable> _sharedBoards = [];
    private readonly Dictionary<string, BasicQuestBase> _sharedBoardQuests = new(StringComparer.Ordinal);
    private WishBoardAvailability? _boardAvailability;
    private ushort? _boardHost;
    private float _nextBoardCheck;
    private float _nextBoardResend;
    private int _boardQuestVersion;

    private void ResetBoardAvailability() {
        _boardAvailability = null;
        _sharedBoardQuests.Clear();
        _boardHost = null;
        _nextBoardCheck = _nextBoardResend = 0;
    }

    private WishBoardAvailability? GetBoardAvailability() {
        if (_boardAvailability != null) return _boardAvailability;
        if (GetHostSyncData() is not { } rules) return null;

        foreach (var quest in QuestManager.GetAllQuests()) {
            if (quest == null || rules.Quests.TryGetValue(quest.name, out var mode) && mode == "own") continue;
            _sharedBoardQuests[quest.name] = quest;
        }
        if (_sharedBoardQuests.Count == 0) return null;
        return _boardAvailability = new WishBoardAvailability(_sharedBoardQuests.Keys);
    }

    private void OnBoardAvailability(ClientPlayerData player, CoopSaveUpdate update) {
        if (QuickIsHost || _netClient.UpdateManager.RestoringQuickWorld || GetCurrentMarker() is not { } marker ||
            !IsMember(player, marker) || !IsFromMemberInSave(player)) return;
        if (GetBoardAvailability()?.Receive(_checkKey, update) == true) {
            _boardHost = player.Id;
            _nextBoardCheck = 0;
        }
    }

    private void UpdateBoardAvailability() {
        if (_netClient.UpdateManager.RestoringQuickWorld || _checkKey == 0) return;
        try {
            var now = Time.unscaledTime;
            if (now < _nextBoardCheck && _boardQuestVersion == QuestManager.Version) return;
            _nextBoardCheck = now + 1f;
            _boardQuestVersion = QuestManager.Version;

            if (QuickIsHost && GetBoardAvailability() is { } availability &&
                availability.Capture(_checkKey, HostOffersWish, now >= _nextBoardResend) is { } update) {
                SendToMembers(update);
                _nextBoardResend = now + 10f;
            }

            _wishBoards.RemoveWhere(board => board == null);
            foreach (var board in _wishBoards) {
                if (board.isActiveAndEnabled && !IsTalking(board)) RefreshBoard(board);
            }
        } catch (Exception e) {
            LogWishError(e);
        }
    }

    private bool HostOffersWish(string name) {
        try {
            var quest = _sharedBoardQuests[name];
            return IsOpenWish(quest) && quest.IsAvailable;
        } catch (Exception e) {
            LogWishError(e);
            return false;
        }
    }

    private static bool IsOpenWish(BasicQuestBase quest) =>
        quest != null && !quest.IsAccepted && quest is not IQuestWithCompletion { IsCompleted: true };

    private bool IsBoardWishAvailable(BasicQuestBase quest) {
        if (!IsOpenWish(quest)) return false;
        if (_boardHost != null) return _boardAvailability?.Available(quest.name) ?? quest.IsAvailable;
        if (!QuickIsHost && _quickHostKey.Length > 0 &&
            _checkedMembers.Any(id => _playerData.TryGetValue(id, out var player) && player.SaveKey == _quickHostKey) &&
            GetBoardAvailability() != null && _sharedBoardQuests.ContainsKey(quest.name)) return false;
        return quest.IsAvailable;
    }

    private List<BasicQuestBase> SharedBoardList(QuestBoardInteractable board) {
        var donation = BoardDonateQuestField?.GetValue(board) as FullQuestBase;
        return board.Quests.Where(group => group != null).SelectMany(group => group.GetQuests())
            .Where(quest => quest != donation && IsBoardWishAvailable(quest)).Distinct().Take(6).ToList();
    }

    private IReadOnlyCollection<QuestGroupBase> OnDisplayedQuests(
        Func<QuestBoardInteractable, IReadOnlyCollection<QuestGroupBase>> orig, QuestBoardInteractable board
    ) {
        try {
            if (_wishBoards.Add(board)) {
                _wishBoards.RemoveWhere(item => item == null);
                _sharedBoards.RemoveWhere(item => item == null);
            }
            if (_checkedMembers.Count > 0 && board.Quests != null) {
                _sharedBoards.Add(board);
                return SharedBoardList(board);
            }
        } catch (Exception e) {
            LogWishTalkError(e);
        }
        return orig(board);
    }

    private void RefreshBoard(QuestBoardInteractable board, bool opening = false) {
        var shared = _checkedMembers.Count > 0;
        if ((!shared && !_sharedBoards.Contains(board)) || board.Quests == null ||
            BoardItemBoardField?.GetValue(board) is not QuestItemBoard items || items == null ||
            IsBoardListOpen(items) || BoardFadeRoutineField?.GetValue(items) != null ||
            BoardAvailableField?.GetValue(items) is not List<BasicQuestBase> previous) return;

        var next = shared ? SharedBoardList(board) : items.GetAvailableQuestsFunc().Cast<BasicQuestBase>().ToList();
        if (!opening && previous.SequenceEqual(next)) return;
        var newWish = next.Any(quest => !quest.HasBeenSeen && !previous.Contains(quest));
        var blocked = items.IsActionsBlocked;
        items.IsActionsBlocked = true;
        try {
            BoardAvailableField.SetValue(items, next);
            items.UpdateList();
            if (shared) _sharedBoards.Add(board);
            else _sharedBoards.Remove(board);
            if (SetupBoardMethod != null && BoardBadgesField?.GetValue(board) is IList badges) {
                badges.Clear();
                if (newWish && BoardIndicatorField?.GetValue(board) is NestedFadeGroupBase indicator && indicator != null) {
                    BoardHiddenField?.SetValue(board, false);
                    indicator.AlphaSelf = 1f;
                }
                SetupBoardMethod.Invoke(board, null);
            }
        } finally {
            items.IsActionsBlocked = blocked;
        }
    }
}
