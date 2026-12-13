extern alias production;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using production::SSMP.Game.Client.Save;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class BossWishDropCheck {
    private static readonly string[] Drops = [
        "Beastfly Remains", "Broodmother Remains", "Giant Gull Remains", "Pickled Roach Egg", "Skull King Fragment"
    ];

    public static void Run() {
        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-7mr", "Peers without shared drops can still join");
        using var stream = typeof(CoopHostSync).Assembly.GetManifestResourceStream("SSMP.Resource.coop-host-sync.json")!;
        using var reader = new StreamReader(stream);
        var rules = JsonConvert.DeserializeObject<CoopHostSyncData>(reader.ReadToEnd())!;
        Require(Drops.ToHashSet().SetEquals(rules.Items.Where(p => p.Value.OnceFor != null).Select(p => p.Key)),
            "Unexpected one-off wish drops");

        foreach (var name in Drops) {
            CheckMerge(rules, name);
            CheckPlay(rules, name);
        }
        Console.WriteLine("Boss wish drops: five drops, save alignment, live pickup and rejoin passed.");
    }

    private static void CheckMerge(CoopHostSyncData rules, string name) {
        var quest = rules.Items[name].OnceFor!.Single();
        JObject Save(int amount, bool done = false, bool egg = false, int hidden = 0) => JObject.FromObject(new {
            playerData = new {
                GourmandGivenEgg = egg,
                Collectables = new { savedData = new[] { new { Name = name, Data = new { Amount = amount, AmountWhileHidden = hidden } } } },
                QuestCompletionData = new { savedData = new[] { new { Name = quest, Data = new { WasEverCompleted = done } } } }
            }
        });

        JObject Join(JObject host, JObject guest) => CoopHostSync.Merge(host, guest, rules, out _)!;
        static int Amount(JObject save) => (int) save.SelectToken("playerData.Collectables.savedData[0].Data.Amount")!;
        var beforeQuest = Save(1);
        beforeQuest["playerData"]!["QuestCompletionData"]!["savedData"] = new JArray();
        var guest = Join(Save(2), Save(0));
        Require(Amount(guest) == 1 && Amount(Join(Save(1), guest)) == 1, $"Repeated merge of {name}");
        Require(Amount(Join(beforeQuest, Save(0))) == 1, $"Missed {name} before accepting its wish");
        Require(Amount(Join(Save(0), Save(1))) == 1, $"Lost guest's {name}");
        Require(Amount(Join(Save(1, done: true), Save(0))) == 0, $"Reissued {name} after completion");
        Require(Amount(Join(Save(1), Save(0, hidden: 1))) == 0, $"Duplicated hidden {name}");
        Require(Amount(Join(Save(1, egg: true), Save(0))) == (name == "Pickled Roach Egg" ? 0 : 1),
            $"Wrong partial delivery for {name}");
    }

    private static void CheckPlay(CoopHostSyncData rules, string name) {
        const ulong check = 0x123456789abcdef0;
        var guest = new BossWishDrops(rules);
        var host = new BossWishDrops(rules);
        var held = 0;
        bool Give(string item) {
            Require(item == name && host.CanCollect(item, held, 0, _ => false, false), $"Invalid grant {item}");
            held++;
            return true;
        }
        List<string>? Update(int version, bool done = false, bool egg = false) =>
            host.Reconcile(version, item => item == name && held > 0, _ => done, egg, Give);

        Require(!guest.IsDrop("Plasmium") && !guest.IsDrop("Simple Key"), "Personal items leaked");
        Require(Update(0) == null && !host.NeedsUpdate(0), "Empty inventory was sent");
        host.Receive(0, 0, [name]);
        host.Receive(check, check - 1, [name]);
        host.Receive(check, check, ["Plasmium", "Simple Key"]);
        Require(!host.NeedsUpdate(0), "Unrelated packet scheduled a grant");
        Require(guest.Reconcile(0, _ => false, _ => false, false, Give) == null, "Empty guest sent an item");
        Require(guest.NeedsUpdate(1), "Missed inventory change");
        var names = guest.Reconcile(1, item => item == name, _ => false, false, Give);
        Require(names is [var sent] && sent == name, $"Didn't send {name}");
        var packet = new Packet();
        new CoopSaveUpdate { Kind = CoopSaveUpdateKind.BossWishDrops, Key = check, Names = names! }.Copy().WriteData(packet);
        var update = new CoopSaveUpdate(new Packet(packet.ToArray()));
        Require(update.Kind == CoopSaveUpdateKind.BossWishDrops && update.Key == check &&
            update.Names.SequenceEqual(names!), "Lost drop data on the wire");
        host.Receive(check, update.Key, update.Names);
        host.Receive(check, check, [name, name]);
        Require(host.NeedsUpdate(0) && Update(0) == null && held == 1, $"Missing or echoed {name}");
        Require(!host.CanCollect(name, held, 0, _ => false, false), "Local pickup duplicated a remote grant");
        Require(Update(1) == null && held == 1, "Shared pickup was broadcast back");
        host.Taken(name);
        held = 0;
        host.Receive(check, check, [name]);
        Require(Update(2) == null && held == 0, "Late offer restored a consumed item");

        host = new BossWishDrops(rules);
        Require(!host.CanCollect(name, 1, 0, _ => false, false) && !host.CanCollect(name, 0, 1, _ => false, false),
            "Allowed a second local pickup");
        host.Receive(check, check, [name]);
        Require(Update(0, done: true) == null && held == 0, "Granted a completed wish");
        host.Receive(check, check, [name]);
        Update(1, egg: true);
        Require(held == (name == "Pickled Roach Egg" ? 0 : 1), "Wrong partial delivery");
        host = new BossWishDrops(rules);
        held = 0;
        guest = new BossWishDrops(rules);
        var snapshot = guest.Reconcile(0, item => item == name, _ => false, false, Give)!;
        host.Receive(check, check, snapshot);
        Update(0);
        Require(held == 1, $"Guest could not restore host's {name}");
        host = new BossWishDrops(rules);
        host.Receive(check, check, snapshot);
        Update(0);
        Require(held == 1, "Simultaneous pickup duplicated a drop");
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new Exception(message);
    }
}
