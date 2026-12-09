extern alias production;

using Newtonsoft.Json;
using production::SSMP.Game.Settings;
using production::SSMP.Networking;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class EnemyDropSettingsCheck {
    private const byte Original = (byte) EnemyDropMultiplier.Original;
    private const byte OneAndAHalf = (byte) EnemyDropMultiplier.OneAndAHalf;
    private const byte Double = (byte) EnemyDropMultiplier.Double;

    public static void Run() {
        var oldConfig = JsonConvert.DeserializeObject<ServerSettings>("{\"LocalClashHitstop\":false}")!;
        Require(!oldConfig.LocalClashHitstop && HasDrops(oldConfig, Original, Original),
            "Missing drop rules in old settings must default to the original amount.");

        var host = new ServerSettings {
            EnemyRosaryDropMultiplier = OneAndAHalf, EnemyShellShardDropMultiplier = Double
        };
        var persisted = JsonConvert.DeserializeObject<ServerSettings>(JsonConvert.SerializeObject(host))!;
        Require(HasDrops(persisted, OneAndAHalf, Double), "Saving and loading the host settings changed the two rules.");
        var unknownConfig = JsonConvert.DeserializeObject<ServerSettings>(
            "{\"EnemyRosaryDropMultiplier\":1,\"EnemyShellShardDropMultiplier\":255}")!;
        Require(HasDrops(unknownConfig, OneAndAHalf, Original), "An unknown selection must fall back for that drop only.");

        var incoming = new ServerSettingsUpdate { ServerSettings = host };
        var updatePacket = new Packet();
        incoming.WriteData(updatePacket);
        var updateWire = updatePacket.ToArray();
        var update = new ServerSettingsUpdate();
        update.ReadData(new Packet(updateWire));
        Require(HasDrops(update.ServerSettings, OneAndAHalf, Double), "The settings update changed the two rules.");
        updateWire[^2] = byte.MaxValue;
        update.ReadData(new Packet(updateWire));
        Require(HasDrops(update.ServerSettings, Original, Double), "An unknown wire value must default to original.");

        var guest = new ServerSettings();
        var changed = new List<string>();
        guest.ChangeEvent += changed.Add;
        guest.SetAllProperties(host);
        guest.SetAllProperties(host);
        Require(HasDrops(guest, OneAndAHalf, Double) && changed.SequenceEqual([
            nameof(ServerSettings.EnemyRosaryDropMultiplier), nameof(ServerSettings.EnemyShellShardDropMultiplier)
        ]), "A connected guest must see one change notification per changed rule.");

        var server = host.GetCopy();
        server.SetAllProperties(oldConfig, includeHostRules: false);
        Require(HasDrops(server, OneAndAHalf, Double) && !server.LocalClashHitstop,
            "An authorized non-host may change existing shared settings, while host rules require the host.");

        var accepted = new ServerInfo {
            ConnectionResult = ServerConnectionResult.Accepted,
            AddonOrder = [3],
            ServerSettingsUpdate = incoming,
            PlayerInfos = [new ServerInfo.PlayerInfo {
                Id = 9, Username = "Host", Team = default, Skin = "", CrestType = default, SaveKey = "", Room = "Room"
            }]
        };
        var joinPacket = new Packet();
        accepted.WriteData(joinPacket);
        var joinReader = new Packet(joinPacket.ToArray());
        var joined = new ServerInfo();
        joined.ReadData(joinReader);
        Require(joined.ConnectionResult == ServerConnectionResult.Accepted &&
                HasDrops(joined.ServerSettingsUpdate.ServerSettings, OneAndAHalf, Double) &&
                joined.PlayerInfos.Single() is { Id: 9, Username: "Host", Room: "Room" } &&
                joinReader.RemainingBytes == 0, "Late join must receive both drop rules and the aligned player list.");

        Require(ModVersion.HandshakeVersion != $"{ModVersion.Short}-3",
            "The previous settings layout must have a different handshake version.");
        Console.WriteLine("Enemy drop settings passed: defaults, persistence, host authority, updates and late join.");
    }

    private static bool HasDrops(ServerSettings settings, byte rosaries, byte shards) =>
        settings.EnemyRosaryDropMultiplier == rosaries && settings.EnemyShellShardDropMultiplier == shards;

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidOperationException(message);
    }
}
