extern alias production;

using Newtonsoft.Json;
using production::SSMP.Game.Settings;
using production::SSMP.Networking;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class CoopSettingsCheck {
    public static void Run() {
        var legacy = JsonConvert.DeserializeObject<ServerSettings>(
            """{"LocalClashHitstop":false,"IsPvpEnabled":true,"TeamsEnabled":true,"NeedleDamage":9}""")!;
        var savedLegacy = JsonConvert.SerializeObject(legacy);
        Require(!savedLegacy.Contains("IsPvpEnabled") && !savedLegacy.Contains("TeamsEnabled") &&
            !savedLegacy.Contains("NeedleDamage"), "Retired settings must be ignored when loading old rooms.");
        Require(Flags(new ServerSettings()) == 1023 && Flags(legacy) == 1023 && !legacy.LocalClashHitstop,
            "New and upgraded rooms must enable every co-op action without resetting other rules.");
        var previous = JsonConvert.DeserializeObject<ServerSettings>(
            "{\"CoopActions\":false,\"CoopBounce\":false,\"CoopHeal\":true,\"CoopDuet\":false}")!;
        Require(Flags(previous) == 1012, "Adding tethers must preserve the previous master switch and individual choices.");
        var withTethers = JsonConvert.DeserializeObject<ServerSettings>(
            "{\"CoopActions\":false,\"CoopHeal\":false,\"CoopTether\":false}")!;
        Require(Flags(withTethers) == 1002, "Carrying and parries must preserve disabled actions and the master switch.");
        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-14mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-15mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-16mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-17mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-19mr" &&
            ModVersion.HandshakeVersion != $"{ModVersion.Short}-20mr" && ModVersion.HandshakeVersion.Length <= 10,
            "Peers with incompatible room settings or silk reach must be rejected at the handshake.");

        for (var flags = 0; flags < 1024; flags++) {
            var host = new ServerSettings {
                CoopActions = (flags & 1) != 0, CoopBounce = (flags & 2) != 0,
                CoopHeal = (flags & 4) != 0, CoopDuet = (flags & 8) != 0, CoopTether = (flags & 16) != 0,
                CoopHandhold = (flags & 32) != 0, CoopGuard = (flags & 64) != 0,
                CoopCrawl = (flags & 128) != 0, CoopClash = (flags & 256) != 0,
                CoopCrossSilk = (flags & 512) != 0
            };
            var saved = JsonConvert.DeserializeObject<ServerSettings>(JsonConvert.SerializeObject(host))!;
            Require(Flags(saved) == flags, "Saving the master switch must retain each individual choice.");
            var server = host.GetCopy();
            server.SetAllProperties(legacy, includeHostRules: false);
            Require(Flags(server) == flags && !server.LocalClashHitstop, "A non-host changed a co-op rule.");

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
                10 - System.Numerics.BitOperations.PopCount((uint) flags),
                "Live updates must apply once per changed co-op rule.");

            var join = new ServerInfo {
                ConnectionResult = ServerConnectionResult.Accepted, AddonOrder = [],
                ServerSettingsUpdate = update, PlayerInfos = []
            };
            var packet = new Packet();
            join.WriteData(packet);
            var reader = new Packet(packet.ToArray());
            var received = new ServerInfo();
            received.ReadData(reader);
            Require(Flags(received.ServerSettingsUpdate.ServerSettings) == flags && reader.RemainingBytes == 0,
                "Joining a room must carry all ten settings without shifting the roster.");
        }
        Console.WriteLine("Co-op actions passed: defaults, persistence, host control, live updates and late join.");
    }

    private static int Flags(ServerSettings s) =>
        (s.CoopActions ? 1 : 0) | (s.CoopBounce ? 2 : 0) | (s.CoopHeal ? 4 : 0) | (s.CoopDuet ? 8 : 0) |
        (s.CoopTether ? 16 : 0) | (s.CoopHandhold ? 32 : 0) | (s.CoopGuard ? 64 : 0) |
        (s.CoopCrawl ? 128 : 0) | (s.CoopClash ? 256 : 0) | (s.CoopCrossSilk ? 512 : 0);

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
