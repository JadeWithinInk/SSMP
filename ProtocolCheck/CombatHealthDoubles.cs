using SSMP.Game.Client.Entity;
using SSMP.Networking.Packet.Data;
using UnityEngine;

internal sealed class HealthManager {
    internal HealthManager() => gameObject.Health = this;
    internal int hp;
    internal bool hasStarted;
    internal string name => "test creature";
    internal UnityEngine.GameObject gameObject { get; } = new();
}

namespace UnityEngine {
    internal sealed partial class GameObject {
        internal HealthManager? Health { get; set; }
    }

    internal static class Mathf {
        internal static int Max(int a, int b) => Math.Max(a, b);
    }
}

namespace SSMP.Game.Client.Entity {
    internal static partial class OwnCreatures {
        internal readonly record struct SummonMaker(string Place, string Fsm, string State, int Action, string Under);
        internal static GameObject? MakeSummonAsTold(string place, SummonMaker maker) => throw new NotSupportedException();
        internal static readonly Dictionary<(string Scene, string Place), GameObject> Summons = new();
        internal static GameObject? Find(string scene, string place) => place.Contains('|') ? null : FindPath(scene, place);
        internal static GameObject? FindPath(string scene, string place) => Summons.GetValueOrDefault((scene, place));
    }

    internal static class OwnThreads {
        internal const ushort WordPart = 3;
        internal static void TookHealth(UnityEngine.GameObject creature) { }
    }
}

namespace SSMP.Game.Client.Save {
    internal partial class CoopSave {
        internal const ushort OwnSetPart = 25;
        internal readonly List<ushort> TakenSummonWords = [];

        internal void ReceiveSummon(CoopSaveUpdate update) => OnOwnCreature(Self, update);
        internal void TickSummons() => UpdateSummonWords();

        private void OnOwnCreature(ClientPlayerData player, CoopSaveUpdate update) {
            if (KeepsSummonWord(player, update)) {
                return;
            }

            TakenSummonWords.Add(update.PartCount);
            if (update.PartCount == OwnSetPart) {
                var health = OwnCreatures.FindPath(update.Scene, update.ObjectPath)!.Health!;
                var step = update.StateName.Length > 0 ? $"{update.FsmName}/{update.StateName}" : null;
                OwnLosses.TakeSet(health, (ushort) update.Key, update.Amounts[0], step);
            }
        }
    }
}
