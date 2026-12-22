extern alias production;

global using CoopHitUpdate = production::SSMP.Networking.Packet.Data.CoopHitUpdate;

using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using UnityEngine;

internal sealed partial class HealthManager {
    internal HealthManager() => gameObject.Health = this;
    internal int hp;
    internal int initHp { get; set; }
    internal HealthManager? sendDamageTo;
    internal bool hasStarted;
    internal bool isDead;
    internal bool isActiveAndEnabled { get; set; } = true;
    internal Transform transform => gameObject.transform;
    internal bool hasSpecialDeath;
    internal string name => gameObject.name;
    internal UnityEngine.GameObject gameObject { get; } = new() { TestName = "test creature" };
}

namespace UnityEngine {
    internal sealed partial class GameObject {
        internal HealthManager? Health { get; set; }
        internal BlackThreadState? Thread { get; set; }
        internal bool WaitingForWave { get; set; }
        internal bool CagesPlayer { get; set; }
        internal bool Revives { get; set; }
    }

    internal static class Mathf {
        internal static int Max(int a, int b) => Math.Max(a, b);
        internal static float Max(float a, float b) => Math.Max(a, b);
    }
}

namespace SSMP.Game.Client {
    internal static class ArenaCoop {
        internal static bool WaitsForItsWave(GameObject creature) => creature.WaitingForWave;
    }
}

namespace SSMP.Game.Client.Entity {
    internal static partial class OwnCreatures {
        internal static bool Has(GameObject creature) => creature.Thread != null || creature.HitstopTarget;
        private static void ForgetDeathLook(GameObject creature) { }
        internal static void ClearDeaths() {
            Dead.Clear();
            Deaths.Clear();
        }
        internal const char SummonPartStart = '|';
        internal readonly record struct SummonMaker(string Place, string Fsm, string State, int Action, string Under);
        internal static GameObject? MakeSummonAsTold(string place, SummonMaker maker) => throw new NotSupportedException();
        internal static readonly Dictionary<(string Scene, string Place), GameObject> Summons = new();
        internal static GameObject? Find(string scene, string place) {
            var target = FindPath(scene, place);
            return place.Contains('|') && target?.Machines.Count == 0 ? null : target;
        }
        internal static GameObject? FindPath(string scene, string place) => Summons.GetValueOrDefault((scene, place));
        internal static (string Scene, string Path)? PathOf(GameObject thing) {
            foreach (var pair in Summons) {
                if (pair.Value == thing) return pair.Key;
            }
            return null;
        }
    }
}

namespace SSMP.Game.Client.Save {
    internal static partial class ThrownThings {
        internal static bool IsThrown(GameObject creature) => creature.Thrown;
        internal const ushort NoPlayer = production::SSMP.Game.Client.Save.ThrownThings.NoPlayer;
        internal const ushort ThrowersPlayer = production::SSMP.Game.Client.Save.ThrownThings.ThrowersPlayer;
        internal static Func<GameObject?, ushort>? CodeOf { get; set; }
        internal static Func<ushort, ushort, ushort, GameObject?>? FigureOf { get; set; }
    }

    internal partial class CoopSave {
        private static void PrepareDeathPose(ClientPlayerData player, HealthManager health, CoopSaveUpdate update) { }
        internal bool ReceiveDeath(CoopSave sender, HealthManager health, CoopSaveUpdate update) =>
            TakeCreatureDeath(sender.Self, health, update, out _);

        internal bool DeferDeath(CoopSave sender, HealthManager health, CoopSaveUpdate update) =>
            KeepDeath(sender.Self, health, update);

        internal bool SendEntryDeath(CoopSave receiver, GameObject creature, string scene, string place) =>
            TellEntryDeath(receiver.Self, creature, scene, place, false);

        internal void SendUnmadeDeaths(CoopSave receiver) => TellUnmadeDeaths(receiver.Self);

        internal bool SkipStrike(CoopSave sender, HealthManager? health, uint strike, bool extra = false, string path = "") =>
            DiedOfBlow(health, sender.Self, new CoopHitUpdate { Scene = "Nest", Path = path, Strike = strike, ExtraDamage = extra });

        internal bool DeferSummon(CoopSave sender, CoopSaveUpdate word) => KeepsSummonWord(sender.Self, word);
        private static bool ComesBackFromDeath(GameObject creature) => creature.Revives;

        internal const ushort OwnLossPart = 24, OwnSetPart = 25, OwnHealPart = 26;
        internal readonly List<ushort> TakenSummonWords = [];

        internal void ReceiveSummon(CoopSaveUpdate update) => OnOwnCreature(Self, update);
        internal void TickSummons() => UpdateSummonWords();
        internal void ActiveSummonHit(HealthManager struck, System.Action strike) {
            if (!KeepsSummonHit(struck, false, strike)) strike();
        }
        internal void PromoteSummons() => OnBecomeSceneHost();
        internal void LeaveSummonRoom() => ResetCreatureScene();
        internal void TickDeaths() => UpdateDeathsOwed();
        internal void TickCreatureSteps() => UpdateComingOut();
        private static bool HasNotRun(GameObject creature) => false;
        private static bool IsStarting(GameObject creature) => false;
        internal Action<ClientPlayerData, CoopSaveUpdate>? OnCreatureWord;
        internal void QueueDeath(GameObject creature, ClientPlayerData sender, CoopSaveUpdate word) =>
            _deathsOwed.Add(creature, (sender, word));
        internal void QueueCreatureStep(GameObject creature, ClientPlayerData sender) {
            if (!_wordsAsItComesOut.TryGetValue(creature, out var words)) _wordsAsItComesOut[creature] = words = [];
            words.Add((sender, new CoopSaveUpdate()));
        }
        internal bool HasCreatureSteps => _wordsAsItComesOut.Count != 0;
        private bool CagesLocalPlayer(GameObject creature) => creature.CagesPlayer;
        private void ClearCreatureSteps() { }
        private void ForgetSceneCreatures() => _summonWords.Clear();
        private void RevealRoomCreatureLooks() { }
        private void ForgetPartLooks(bool finishLocally) { }
        private void TellEarlyComers() { }

        private void OnOwnCreature(ClientPlayerData player, CoopSaveUpdate update) {
            if (OnCreatureWord is { } take) {
                take(player, update);
                return;
            }

            if (KeepsSummonWord(player, update)) {
                return;
            }

            TakenSummonWords.Add(update.PartCount);
            if (update.PartCount == OwnSetPart) {
                TakeWordOfHealth(player, update);
            }
        }

        private void TakeWordOfHealth(ClientPlayerData player, CoopSaveUpdate update) {
            if (OwnCreatures.FindPath(update.Scene, update.ObjectPath)?.Health is not { } health) return;
            TakeHealthSet(health, update);
        }
    }
}
