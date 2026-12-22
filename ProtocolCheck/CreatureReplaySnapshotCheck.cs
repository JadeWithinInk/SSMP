using SSMP.Game.Client;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;
using UnityEngine;

namespace ProtocolCheck;

internal static class CreatureReplaySnapshotCheck {
    public static void Run() {
        var queue = new Dictionary<string, List<string>> {
            ["first"] = ["queued action"],
            ["consumed"] = ["old death"],
            ["replaced"] = ["old attack"]
        };

        using var pending = CreatureReplaySnapshot.Copy(queue);
        var played = new List<string>();
        foreach (var pair in pending.Items) {
            if (!CreatureReplaySnapshot.IsCurrent(queue, pair)) {
                continue;
            }

            queue.Remove(pair.Key);
            played.AddRange(pair.Value);
            if (pair.Key == "first") {
                queue.Remove("consumed");
                queue["replaced"] = ["new attack"];

                using var nested = CreatureReplaySnapshot.Copy(queue.Keys);
                Expect(nested.Items.SequenceEqual(new[] { "replaced" }),
                    "A reentrant snapshot must see the current work");
                Expect(pending.Items.Length == 3, "The outer snapshot must remain intact");
            }
        }

        Expect(played.SequenceEqual(new[] { "queued action" }), "Removed or replaced work must not replay");
        Expect(queue["replaced"].Single() == "new attack", "Replacement work must survive until the next update");
        try {
            PendingDeathsOnHandoff();
            ResetDuringDeath(stayInRoom: false);
            ResetDuringDeath(stayInRoom: true);
            ReplacedCreature();
        } finally {
            OwnCreatures.Summons.Clear();
        }
        Console.WriteLine("Creature replay snapshot passed: nested copy, replacement, handoff and pending deaths.");
    }

    private static CoopSaveUpdate Death(GameObject creature, string place, ushort part) {
        OwnCreatures.Summons[("Nest", place)] = creature;
        return new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.OwnCreature, Scene = "Nest", ObjectPath = place, PartCount = part
        };
    }

    private static void PendingDeathsOnHandoff() {
        var save = new CoopSave(1);
        var host = new ClientPlayerData(0, "host", "Nest", "host");
        var wave = new GameObject { WaitingForWave = true };
        var cage = new GameObject { CagesPlayer = true };
        var gone = Death(wave, "wave", 1);
        var died = Death(cage, "cage", 2);
        save.QueueCreatureStep(new GameObject(), host);
        save.QueueDeath(wave, host, gone);
        save.QueueDeath(cage, host, died);
        var played = new List<(ClientPlayerData, CoopSaveUpdate)>();
        save.OnCreatureWord = (player, word) => {
            played.Add((player, word));
            if (played.Count == 1) {
                save.TickDeaths();
            }
        };

        save.OnBecomeSceneHost();
        save.TickDeaths();
        Expect(!save.HasCreatureSteps && played.Count == 0, "Handoff played an old step or a blocked death.");
        wave.WaitingForWave = false;
        save.TickDeaths();
        Expect(played.SequenceEqual([(host, gone)]), "Handoff lost the pending removal when the wave started.");
        cage.CagesPlayer = false;
        save.TickDeaths();
        save.TickDeaths();
        Expect(played.SequenceEqual([(host, gone), (host, died)]), "A death after release was lost or replayed twice.");
    }

    private static void ResetDuringDeath(bool stayInRoom) {
        var save = new CoopSave(1);
        var first = new GameObject();
        var next = new GameObject();
        save.QueueDeath(first, save.Self, Death(first, "first", 2));
        save.QueueDeath(next, save.Self, Death(next, "next", 2));
        var calls = 0;
        save.OnCreatureWord = (_, _) => {
            calls++;
            if (stayInRoom) {
                save.OnBecomeSceneHost();
            } else {
                save.LeaveSummonRoom();
            }
        };
        save.TickDeaths();
        Expect(calls == 1, "The previous replay continued after a reset in a death callback.");
        save.TickDeaths();
        Expect(calls == (stayInRoom ? 2 : 1), "Only a same-room handoff should retain the second death.");
    }

    private static void ReplacedCreature() {
        var save = new CoopSave(1);
        var original = new GameObject();
        save.QueueDeath(original, save.Self, Death(original, "reused", 2));
        OwnCreatures.Summons[("Nest", "reused")] = new GameObject();
        save.OnCreatureWord = (_, _) => throw new InvalidOperationException("A death followed a path to another creature.");
        save.TickDeaths();
        OwnCreatures.Summons[("Nest", "reused")] = original;
        save.TickDeaths();
    }

    private static void Expect(bool condition, string message) {
        if (!condition) {
            throw new InvalidOperationException(message);
        }
    }
}
