extern alias production;

using Newtonsoft.Json;
using production::SSMP.Game.Client.Save;
using production::SSMP.Game.Settings;
using production::SSMP.Networking;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class CoopSettingsCheck {
    public static void Run() {
        CheckRescueRuleReset();
        const int ruleCount = 11;
        const int all = (1 << ruleCount) - 1;
        var legacy = JsonConvert.DeserializeObject<ServerSettings>(
            """{"LocalClashHitstop":false,"IsPvpEnabled":true,"TeamsEnabled":true,"NeedleDamage":9}""")!;
        var savedLegacy = JsonConvert.SerializeObject(legacy);
        Require(!savedLegacy.Contains("IsPvpEnabled") && !savedLegacy.Contains("TeamsEnabled") &&
            !savedLegacy.Contains("NeedleDamage"), "Retired settings must be ignored when loading old rooms.");
        Require(Flags(new ServerSettings()) == all && Flags(legacy) == all && !legacy.LocalClashHitstop,
            "New and upgraded rooms must enable every co-op action without resetting other rules.");
        Require(new ServerSettings().IncreaseRescueHits && legacy.IncreaseRescueHits,
            "New and upgraded rooms must keep progressive rescue hits by default.");
        var previous = JsonConvert.DeserializeObject<ServerSettings>(
            "{\"CoopActions\":false,\"CoopBounce\":false,\"CoopHeal\":true,\"CoopDuet\":false}")!;
        Require(Flags(previous) == (all & ~(1 | 2 | 8)), "Upgrading must preserve the master switch and individual choices.");
        Require(previous.IncreaseRescueHits && !ServerSettings.IsCoopRule(nameof(ServerSettings.IncreaseRescueHits)),
            "Disabling co-op actions must not disable progressive rescues.");
        var withTethers = JsonConvert.DeserializeObject<ServerSettings>(
            "{\"CoopActions\":false,\"CoopHeal\":false,\"CoopTether\":false}")!;
        Require(Flags(withTethers) == (all & ~(1 | 4 | 16)), "Adding combos must preserve disabled actions.");
        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-14mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-15mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-16mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-17mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-19mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-20mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-29mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-30mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-32mr",
            "Peers with incompatible room settings, silk reach or cocoon shields must be rejected at the handshake.");

        for (var flags = 0; flags <= all; flags++) {
            var host = new ServerSettings {
                CoopActions = (flags & 1) != 0, CoopBounce = (flags & 2) != 0,
                CoopHeal = (flags & 4) != 0, CoopDuet = (flags & 8) != 0, CoopTether = (flags & 16) != 0,
                CoopHandhold = (flags & 32) != 0, CoopGuard = (flags & 64) != 0,
                CoopCrawl = (flags & 128) != 0, CoopClash = (flags & 256) != 0,
                CoopCrossSilk = (flags & 512) != 0, CoopSilkCombos = (flags & 1024) != 0,
                IncreaseRescueHits = false
            };
            var saved = JsonConvert.DeserializeObject<ServerSettings>(JsonConvert.SerializeObject(host))!;
            Require(Flags(saved) == flags, "Saving the master switch must retain each individual choice.");
            var server = host.GetCopy();
            Require(Flags(server) == flags, "Copying settings changed a co-op rule.");
            Require(!saved.IncreaseRescueHits && !server.IncreaseRescueHits,
                "Saving or copying a fixed rescue target turned progression back on.");

            var update = new ServerSettingsUpdate { ServerSettings = server };
            var wire = new Packet();
            update.WriteData(wire);
            var incoming = new ServerSettingsUpdate();
            incoming.ReadData(new Packet(wire.ToArray()));
            var guest = new ServerSettings();
            var changes = new List<string>();
            guest.ChangeEvent += changes.Add;
            guest.SetAllProperties(incoming.ServerSettings);
            guest.SetAllProperties(incoming.ServerSettings);
            Require(Flags(guest) == flags && changes.Count(ServerSettings.IsCoopRule) ==
                ruleCount - System.Numerics.BitOperations.PopCount((uint) flags),
                "Live updates must apply once per changed co-op rule.");
            Require(!guest.IncreaseRescueHits &&
                changes.Count(name => name == nameof(ServerSettings.IncreaseRescueHits)) == 1,
                "A live rescue rule change must apply exactly once.");

            var join = new ServerInfo {
                ConnectionResult = ServerConnectionResult.Accepted,
                ServerSettingsUpdate = update, PlayerInfos = []
            };
            var packet = new Packet();
            join.WriteData(packet);
            var reader = new Packet(packet.ToArray());
            var received = new ServerInfo();
            received.ReadData(reader);
            Require(!received.ServerSettingsUpdate.ServerSettings.IncreaseRescueHits &&
                Flags(received.ServerSettingsUpdate.ServerSettings) == flags && reader.RemainingBytes == 0,
                "Joining a room must carry every co-op setting without shifting the roster.");
        }
        Console.WriteLine("Co-op actions passed: defaults, persistence, host control, live updates and late join.");
    }

    private static void CheckRescueRuleReset() {
        var host = new ServerSettings();
        var guest = new ServerSettings();
        var progress = new RescueProgress();
        ushort Target() => progress.Begin(guest, false, false);
        void ReceiveLatest() {
            var wire = new Packet();
            new ServerSettingsUpdate { ServerSettings = host.GetCopy() }.WriteData(wire);
            var update = new ServerSettingsUpdate();
            update.ReadData(new Packet(wire.ToArray()));
            guest.SetAllProperties(update.ServerSettings);
        }

        for (var i = 0; i < 4; i++) progress.Rescued(Target());
        Require(Target() == 13, "The guest did not reach the highest cocoon target.");
        host.IncreaseRescueHits = false;
        host.IncreaseRescueHits = true;
        Require(!JsonConvert.SerializeObject(host).Contains(nameof(ServerSettings.RescueRuleRevision)),
            "A room's live rescue reset must not be saved in the host configuration.");
        ReceiveLatest();
        Require(guest.IncreaseRescueHits && Target() == 5,
            "Receiving only the final enabled state must reset the guest's rescue count.");
        progress.Rescued(5);
        ReceiveLatest();
        Require(Target() == 7, "Replaying the host's reset cleared a later rescue.");
    }

    private static int Flags(ServerSettings s) =>
        (s.CoopActions ? 1 : 0) | (s.CoopBounce ? 2 : 0) | (s.CoopHeal ? 4 : 0) | (s.CoopDuet ? 8 : 0) |
        (s.CoopTether ? 16 : 0) | (s.CoopHandhold ? 32 : 0) | (s.CoopGuard ? 64 : 0) |
        (s.CoopCrawl ? 128 : 0) | (s.CoopClash ? 256 : 0) | (s.CoopCrossSilk ? 512 : 0) |
        (s.CoopSilkCombos ? 1024 : 0);

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
