using System.Reflection;
using SSMP.Networking.Packet.Data;
using TeamCherry.NestedFadeGroup;

namespace TeamCherry.NestedFadeGroup {
    internal sealed class NestedFadeGroupBase {
        public float AlphaSelf { get; set; }
    }
}

namespace SSMP.Game.Client.Save {
    internal static class QuestManager {
        internal static int Version { get; set; }
        internal static BasicQuestBase[] Quests { get; set; } = [];
        internal static IEnumerable<BasicQuestBase> GetAllQuests() => Quests;
    }

    internal abstract class QuestGroupBase {
        public abstract IEnumerable<BasicQuestBase> GetQuests();
    }

    internal class BasicQuestBase(string name) : QuestGroupBase {
        public string name { get; } = name;
        public bool HasBeenSeen { get; set; }
        public bool IsAvailable { get; set; }
        public bool IsAccepted { get; set; }
        public override IEnumerable<BasicQuestBase> GetQuests() => [this];
    }

    internal interface IQuestWithCompletion {
        bool IsCompleted { get; }
    }

    internal sealed class FullQuestBase(string name) : BasicQuestBase(name), IQuestWithCompletion {
        public bool IsCompleted { get; set; }
    }

    internal sealed class QuestItemBoard {
        public List<BasicQuestBase> availableQuests = [];
        public Func<IReadOnlyCollection<QuestGroupBase>> GetAvailableQuestsFunc = () => [];
        public object? fadeStateRoutine = null;
        public bool IsActionsBlocked { get; set; }
        public bool Open { get; set; }
        public int Updates { get; private set; }

        public void UpdateList() {
            if (!IsActionsBlocked || Open) throw new InvalidOperationException("Interrupted active input");
            Updates++;
        }
    }

    internal sealed class QuestBoardInteractable(params QuestGroupBase[] quests) {
        public readonly QuestItemBoard questBoard = new();
        public readonly List<BasicQuestBase> boardQuests = [];
        public readonly NestedFadeGroupBase newQuestIndicator = new();
        public bool questDisplayHidden = true;
        public FullQuestBase? donateQuest = null;
        public bool isActiveAndEnabled => true;
        public bool Talking { get; set; }
        public QuestGroupBase[] Quests => quests;
        private void SetupQuestDisplay() => boardQuests.AddRange(questBoard.availableQuests);
    }

    internal partial class CoopSave {
        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly FieldInfo? BoardItemBoardField = typeof(QuestBoardInteractable).GetField("questBoard");
        private static readonly FieldInfo? BoardDonateQuestField = typeof(QuestBoardInteractable).GetField("donateQuest");
        private static readonly FieldInfo? BoardFadeRoutineField = typeof(QuestItemBoard).GetField("fadeStateRoutine");
        private ulong _checkKey = 42;
        private static bool IsTalking(QuestBoardInteractable board) => board.Talking;
        private static bool IsBoardListOpen(QuestItemBoard board) => board.Open;
        private static object GetCurrentMarker() => new();
        private bool IsMember(ClientPlayerData player, object marker) => _playerData.ContainsKey(player.Id);
        private bool IsFromMemberInSave(ClientPlayerData player) => _checkedMembers.Contains(player.Id);
        private static void LogWishError(Exception e) => throw new InvalidOperationException("Board update failed", e);
        private static void LogWishTalkError(Exception e) => throw new InvalidOperationException("Board list failed", e);
        private void SendToMembers(CoopSaveUpdate update) => Send(update);
        private sealed class Rules {
            public Dictionary<string, string> Quests { get; } = new() { ["Courier"] = "own" };
        }
        private static Rules GetHostSyncData() => new();
        internal void ExpectBoardHost(CoopSave host) => _quickHostKey = host.Self.SaveKey;
        internal void OpenBoard(QuestBoardInteractable board) => RefreshBoard(board, opening: true);
        internal void BoardTick() => UpdateBoardAvailability();
        internal void BoardPacket(CoopSave other, CoopSaveUpdate packet) => OnBoardAvailability(other.Self, packet);
        internal void ResetBoard(ulong key) {
            _checkKey = key;
            ResetBoardAvailability();
        }
        internal bool CanTake(BasicQuestBase quest) => IsBoardWishAvailable(quest);
        internal IEnumerable<string> ListBoard(QuestBoardInteractable board) =>
            OnDisplayedQuests(_ => [], board).Cast<BasicQuestBase>().Select(quest => quest.name);
    }
}
