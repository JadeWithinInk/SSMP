extern alias production;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SSMP.Networking.Client;
using SSMP.Networking.Packet.Data;

namespace UnityEngine {
    internal static class Time {
        internal static float deltaTime { get; set; }
        internal static double timeAsDouble { get; set; }
        internal static float timeScale { get; set; } = 1f;
        internal static float realtimeSinceStartup { get; set; }
        internal static float unscaledTime { get; set; }
    }

    internal static class Application {
        internal static string persistentDataPath { get; set; } = "";
    }
}

namespace GlobalEnums {
    internal enum MapZone { NONE, DOCKS, MEMORY }
}
namespace TeamCherry.Localization {
    internal static class Language {
        internal static int Selected;
        internal static int CurrentLanguage() => Selected;
    }
}
internal sealed class GameMap {
    private GlobalEnums.MapZone GetMapZoneFromSceneName(string scene) =>
        scene == "BossGate" ? GlobalEnums.MapZone.DOCKS : GlobalEnums.MapZone.NONE;
}

internal sealed record SaveGameData(JObject playerData, JObject sceneData);

internal static class SaveDataUtility {
    internal static string SerializeSaveData(SaveGameData data, object? _) => JsonConvert.SerializeObject(data);
}

internal sealed class GameManager {
    internal readonly JObject playerData = new();
    internal readonly JObject sceneData = new();
    internal float PlayTime { get; set; }
    internal SaveGameData CreateSaveGameData(int slot) {
        playerData["playTime"] = PlayTime;
        if ((bool?) playerData["IsCurrentCrestTemp"] == true) {
            playerData["CurrentCrestID"] = playerData["PreviousCrestID"];
            playerData["PreviousCrestID"] = "";
            playerData["IsCurrentCrestTemp"] = false;
        }
        return new SaveGameData(playerData, sceneData);
    }

    internal int RoomFreezes { get; set; }
    internal void FreezeMoment(GlobalEnums.FreezeMomentTypes type, Action? onFinish) => RoomFreezes++;
    internal static GameManager UnsafeInstance => instance;
    internal readonly GameMap gameMap = new();
    internal string sceneName => "DifferentScene";
    internal GlobalEnums.MapZone Zone { get; set; }
    internal GlobalEnums.MapZone GetCurrentMapZoneEnum() => Zone;
    internal static string GetFormattedMapZoneStringV2(GlobalEnums.MapZone zone) =>
        TeamCherry.Localization.Language.Selected == 0 ? "Deep Docks" : "深坞";
    internal static GameManager instance { get; } = new();
    internal int profileID { get; } = 1;
}

namespace SSMP.Logging {
    internal static class Logger {
        internal static void Info(string message) { }
        internal static void Warn(string message) { }
        internal static void Error(string message) => throw new InvalidOperationException(message);
    }
}

namespace SSMP.Util {
    internal static class FileUtil {
        internal static string GetConfigPath() => UnityEngine.Application.persistentDataPath;
    }

    internal static class Lang {
        internal static string Pick(string en, string zh) => en;
    }

    internal static class SceneUtil {
        internal static string GetCurrentSceneName() => "BossGate";
    }
}

namespace SSMP.Networking.Packet.Data {
    internal enum CoopSaveUpdateKind { QuickSession, WishBoardAvailability, DepartureReadiness, OwnCreature, RescueLost }
    internal static class CoopTargets {
        internal const ushort Everyone = ushort.MaxValue;
    }

    internal sealed class CoopSaveUpdate {
        internal string PartnerKey = "";
        internal float CameAt { get; set; }
        internal CoopSaveUpdateKind Kind;
        internal ulong Key, Sequence;
        internal ushort Part, TargetId, PartCount, PlayerId;
        internal string Scene = "", ObjectPath = "", StateName = "", FsmName = "";
        internal List<string> Names = new();
        internal List<string> FlagNames = new();
        internal List<int> FlagValues = new();
        internal List<int> Amounts = new();
        internal List<float> Values = new();
        internal byte[] Bytes = [];
    }
}

namespace SSMP.Game.Client {
    internal static class RematchCatalog {
        internal static (string Id, string Name)[] Choices() => [("lace", "Lace"), ("phantom", "Phantom")];
        internal static string NameOf(string id) => id;
        internal static string SceneOf(string id) => id switch { "lace" => "Bone_East_12", "phantom" => "Organ_01", _ => "" };
        internal static bool Available(string id) => SceneOf(id).Length != 0;
    }

    internal sealed record ClientPlayerData(ushort Id, string SaveKey, string Room, string Username) {
        internal production::SSMP.Game.Client.RemoteMovement Movement { get; } = new();
        internal long LastRoomOrder { get; set; }
        internal bool IsInLocalScene { get; set; } = true;
    }
}

namespace SSMP.Game.Client.Save {
    internal partial class CoopSave(ushort id) {
        private const float HostSaveSendInterval = 0.05f;
        private const int HostSavePartsPerSend = 8;
        private readonly Dictionary<ushort, ClientPlayerData> _playerData = new();
        private readonly HashSet<ushort> _checkedMembers = new();
        private readonly FakeNet _netClient = new();
        internal Func<bool>? IsHosting { get; set; } = () => id == 0;
        internal Func<bool>? IsLeavingOnDebugTrip { get; set; }
        private string LocalKey => "member-" + id;
        private string? _prepared;
        internal string State { get; set; } = "";
        internal int Captures { get; private set; }
        internal bool RejectPreparation { get; set; }
        internal bool RejectCommit { get; set; }
        internal bool Frozen { get; private set; }
        internal ulong Epoch => _netClient.Epoch;
        internal bool Connected => _netClient.IsConnected;
        internal void BeginConnectionAttempt() => _netClient.ConnectionStatus = ClientConnectionStatus.Connecting;
        internal Func<bool> SteelProtectionEnabled { get; set; } = () => false;
        internal bool SteelRuntimeSlotActive { get; set; } = true;
        internal bool HasLocalSteelDeath { get; private set; }
        internal int VanillaDeaths { get; private set; }
        internal bool SteelHeld { get; private set; }

        internal void ReceiveFatalHit() {
            if (HasLocalSteelDeath) return;
            if (!CanInterceptSteelDeath) {
                VanillaDeaths++;
                return;
            }
            HasLocalSteelDeath = true;
            HoldSteelRuntime();
            ReportLocalSteelDeath();
        }

        private void HoldSteelRuntime() => SteelHeld = true;

        private void FinishSteelRuntime(bool acceptDeath) {
            if (HasLocalSteelDeath && acceptDeath) VanillaDeaths++;
            HasLocalSteelDeath = false;
            SteelHeld = false;
        }

        internal readonly Queue<CoopSaveUpdate> Sent = new();
        internal Action<CoopSaveUpdate>? Transmit;
        internal Action<ulong, IEnumerable<ushort>>? EpochChanged { set => _netClient.EpochChanged = value; }
        internal readonly ClientPlayerData Self = new(id, "member-" + id, "BossGate", "player" + id);

        internal void Connect(CoopSave other, bool loaded = true) {
            _netClient.IsConnected = true;
            _playerData[other.Self.Id] = loaded ? other.Self : other.Self with { Room = "" };
            if (loaded) _checkedMembers.Add(other.Self.Id);
            DisconnectQuickSession = () => _netClient.IsConnected = false;
        }
        internal void LosePeer(CoopSave peer) {
            _playerData.Remove(peer.Self.Id);
            _checkedMembers.Remove(peer.Self.Id);
            QuickPlayerLeft(peer.Self.Id);
        }

        internal void LoseConnection() {
            _netClient.IsConnected = false;
            Sent.Clear();
            ResetQuickConnection();
            _playerData.Clear();
            _checkedMembers.Clear();
        }

        internal void Receive(CoopSave other, CoopSaveUpdate packet) => ReceiveQuick(other.Self, packet);
        internal void Tick() => UpdateQuickSession();
        private void Send(CoopSaveUpdate update) {
            if (Transmit != null) Transmit(update);
            else Sent.Enqueue(update);
        }
        private QuickSaveRecord? _slotRecord;
        internal bool RejectSlotWrite { get; set; }
        internal bool DelaySlotWrite { get; set; }
        internal Action? CompleteSlotWrite { get; private set; }
        internal long Generation { get; private set; }
        internal bool RoomSafeForSave { get; set; } = true;
        internal bool CanPlayRematch { get; set; } = true;
        internal bool RematchCanGather { get; set; } = true;
        internal bool RematchProtected => _adventure != null;
        internal int Restores { get; private set; }
        internal bool RestoreFailed { get; private set; }
        internal bool SlowReturn { get; set; }
        internal Action? Arrive { get; private set; }
        internal readonly GameManager Adventure = new();
        private JObject? _adventure;

        private void CaptureRematch(string scene) {
            if (!RoomSafeForSave || Frozen || RematchProtected) throw new InvalidOperationException("unsafe capture");
            Frozen = true;
            Adventure.playerData["state"] = State;
            _adventure = RematchSnapshot.Capture(Adventure);
        }

        private void StartRematchRuntime() {
            if (!Frozen || !RematchProtected) throw new InvalidOperationException("unprotected entry");
            Frozen = false;
            _netClient.UpdateManager.RestoringQuickWorld = false;
        }

        private void RestoreRematch(Action<bool> done) {
            Restores++;
            Arrive = () => {
                Arrive = null;
                Frozen = true;
                if (!RejectCommit) {
                    var copy = _adventure?.ToObject<SaveGameData>() ?? throw new InvalidOperationException("lost snapshot");
                    Adventure.playerData.RemoveAll();
                    Adventure.playerData.Merge(copy.playerData);
                    Adventure.sceneData.RemoveAll();
                    Adventure.sceneData.Merge(copy.sceneData);
                    State = (string) Adventure.playerData["state"]!;
                }
                done(!RejectCommit);
            };
            if (!SlowReturn) Arrive();
        }

        private void FailRematchRestore() => RestoreFailed = true;
        private void DiscardRematch() {
            Frozen = false;
            _adventure = null;
            _netClient.UpdateManager.RestoringQuickWorld = false;
        }
        internal void TestWipe() => RematchWiped();
        internal int IncomingDamage(int amount) => RematchDamage(amount);
        internal string? QuickSavedScene => _quickSavedScene;
        internal void SaveBeforeBoss() => StartQuickRound(false, beforeBoss: true);
        private bool CanCommitQuickSave(string _) => RoomSafeForSave;
        private (long, long) GetUnifiedStamp(int slot) => (_slotRecord?.SavedUtc.Ticks ?? 0, 0);
        private QuickSaveRecord? PrepareUnifiedLoad(int slot, IReadOnlyCollection<string> keys) =>
            _slotRecord != null && keys.ToHashSet().SetEquals(_slotRecord.Players.Keys) ? _slotRecord : null;
        private QuickSaveLocation? DescribeUnifiedLoad(int slot, IEnumerable<string> keys, out ulong generation) {
            var record = PrepareUnifiedLoad(slot, keys.ToArray());
            generation = (ulong) (record?.SavedUtc.Ticks ?? 0);
            return record == null ? null : new QuickSaveLocation(record.Scene, record.SavedUtc);
        }
        private void RememberUnifiedGeneration(int slot, long ticks) => Generation = ticks;
        private void CommitUnifiedSave(int slot, QuickSaveRecord record, Action<bool> done) {
            void Write() {
                CompleteSlotWrite = null;
                if (!RejectSlotWrite) _slotRecord = record;
                done(!RejectSlotWrite);
            }
            if (DelaySlotWrite) CompleteSlotWrite = Write;
            else Write();
        }
        private void InvalidateUnifiedSlot(int slot, Action<bool> done) {
            if (!RejectSlotWrite) _slotRecord = null;
            done(!RejectSlotWrite);
        }
        private void FreezeQuickMember(string scene) => Frozen = true;
        private sealed record QuickMember(int Slot, string Player, string Scene, string Place, long Generation = 0) {
            internal QuickMember PositionOnly(long generation) => this with { Generation = generation };
        }
        internal void DieAt(int room) => BeginDeathReturn(room, "Bench");
        internal string? GetUp(int room, bool ready = true, string scene = "Bench") =>
            TakeDeathReturn(room, scene, ready)?.Place;
        internal void SitOnBench() {
            _slotRecord = null;
            _quickSendCatalog = true;
        }
        private string CaptureQuickMember(string scene, out QuickMember captured) {
            if (!Frozen) throw new InvalidOperationException("captured before freezing");
            captured = new QuickMember(QuickSlot, LocalKey, scene, State);
            Captures++;
            return State;
        }
        private void PrepareQuickRestore(string json, string scene) {
            if (RejectPreparation) {
                throw new InvalidOperationException("busy player");
            }
            Frozen = true;
            _prepared = json;
        }
        private void CommitQuickRestore(Action<bool> done) {
            if (!RejectCommit) {
                State = _prepared ?? throw new InvalidOperationException("applied before preparation");
                ResetDepartures();
                PlayerData.instance = _story;
                _story.SetLeft(SavedDepartures);
                RememberLoadedStory();
            }
            done(!RejectCommit);
        }

        internal sealed class PlayerData {
            internal static PlayerData instance = null!;
            public bool ArchitectLeft, BoneBottomShopKeepLeft, HalfwayPatronLeftGone, HalfwayPatronRightGone;
            public bool ShakraFinalQuestAppear, MapperLeftBoneForest, MapperLeftBonetown, MapperLeftPeak;
            public bool antMerchantKilled, ant21_ExtraBattleAdded, garmondFinalQuestReady, pinstressStoppedResting;
            public bool savedGrindleInCitadel, grindleInSong_08, cityMerchantInLibrary03Left, BallowLeftSauna;
            public int shermaPos, grindleChestLocation, enclaveLevel, geo;
            public enum Location { Start, Moved }
            public Location SethNpcLocation;
            internal bool Ready;
            internal void SetLeft(bool value) =>
                ArchitectLeft = BoneBottomShopKeepLeft = HalfwayPatronLeftGone = HalfwayPatronRightGone = value;
            internal bool GetBool(string name) => (bool?) typeof(PlayerData).GetField(name)?.GetValue(this) ?? Ready;
        }

        private readonly PlayerData _story = new();
        private static System.Reflection.FieldInfo[] GetStoryFields() => typeof(PlayerData).GetFields();
        internal PlayerData Story => _story;
        internal void PassTime(Action<PlayerData> advance) {
            PlayerData.instance = _story;
            if (_knownStoryValues == null) RememberLoadedStory();
            AdvanceWorldTime(_ => advance(_story), GameManager.instance);
        }

        private int[]? _knownStoryValues;
        private void RememberStoryFlags() => _knownStoryValues = [];
        private string GetCheckedNames() => string.Join(", ", _checkedMembers);
        private static string JoinNames(List<string> names) => string.Join(", ", names);
        internal bool SavedDepartures { get; set; }
        internal int DepartureCount => Departures.Count(pair => _story.GetBool(pair.Left));
        internal void CheckDepartures() {
            PlayerData.instance = _story;
            HoldDeparturesNow("a look at the story flags");
        }

        internal void TryDeparture(CoopSave peer, bool localReady, bool peerReady) {
            PlayerData.instance = _story;
            _story.SetLeft(true);
            _story.Ready = localReady;
            OnDepartureReadiness(peer.Self, new CoopSaveUpdate {
                FlagNames = Departures.Select(pair => pair.Ready).ToList(),
                FlagValues = Departures.Select(_ => peerReady ? 1 : 0).ToList()
            });
        }

        private void ReleaseQuickRuntime() { Frozen = false; _prepared = null; }

        private sealed class FakeNet {
            internal ClientConnectionStatus ConnectionStatus = ClientConnectionStatus.Connected;
            internal bool IsConnected {
                get => ConnectionStatus == ClientConnectionStatus.Connected;
                set => ConnectionStatus = value ? ClientConnectionStatus.Connected : ClientConnectionStatus.NotConnected;
            }
            internal ulong Epoch { get; private set; }
            internal Action<ulong, IEnumerable<ushort>>? EpochChanged;
            internal readonly FakeUpdates UpdateManager = new();
            internal void BeginQuickEpoch(ulong epoch, IEnumerable<ushort> participants) {
                UpdateManager.RestoringQuickWorld = true;
                EpochChanged?.Invoke(epoch, participants);
                Epoch = epoch;
            }
        }

        private sealed class FakeUpdates {
            internal bool RestoringQuickWorld { get; set; }
            internal void SetSceneResyncRequest() { }
        }
    }
}
