extern alias production;

using production::SSMP.Game.Settings;
using production::SSMP.Networking;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Connection;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Util;

namespace ProtocolCheck;

internal static class VersionMismatchChecks {
    public static void Run() {
        const string local = "0.7.3-9mr";
        const string steam = "0.7.3.0+59b7c081";
        const string guest = "0.0.1-1";
        var rejection = ModVersion.RejectionForJoining(guest);
        foreach (var text in rejection.Split('\n').Append(rejection).Append(rejection.Replace("\n", "\r\n"))) {
            if (VersionMismatch.FromRejection(text, guest) is not {
                Difference: VersionDifference.LocalOlder,
                LocalVersion: "0.0.1"
            } conflict || conflict.HostVersion != ModVersion.Short) {
                throw new InvalidOperationException("The host's actual version rejection was not recognized.");
            }
        }

        const string same = "模组版本不同：房主是 0.7.3-8mr，你是 0.7.3-9mr。两边都更新到最新版再连。";
        const string older = "房主的模组版本比你的旧（你是 0.7.3）。两边都更新到最新版再连。";
        const string legacy = "The host's mod is an older version than yours (0.7.3). Both update to the newest one, then join.";
        if (VersionMismatch.FromRejection(same, local)?.Difference != VersionDifference.DifferentBuild ||
            VersionMismatch.FromRejection(older, local) is not { HostVersion: null, Difference: VersionDifference.HostOlder } ||
            VersionMismatch.FromRejection(legacy, local)?.Difference != VersionDifference.HostOlder ||
            VersionMismatch.FromRejection(ModVersion.RejectionForJoining(null), guest)?.HostVersion != ModVersion.Short ||
            VersionMismatch.FromRejection(same.Replace("0.7.3-8mr", "0.6.5"), local)?.Difference != VersionDifference.HostOlder ||
            VersionMismatch.FromSteam("0.7.10.0+abcdef", steam) is not {
                HostVersion: "0.7.10",
                LocalVersion: "0.7.3", Difference: VersionDifference.LocalOlder
            } ||
            VersionMismatch.FromSteam("0.7.2.0", steam)?.Difference != VersionDifference.HostOlder ||
            VersionMismatch.FromSteam("0.7.3.0+abcdef", steam)?.Difference != VersionDifference.DifferentBuild ||
            VersionMismatch.FromSteam("<b>0.9.0</b>", steam) is not { HostVersion: null, Difference: VersionDifference.Unknown }) {
            throw new InvalidOperationException("Wrong update direction or unsuitable version text.");
        }

        if (VersionMismatch.FromSteam("", steam) != null || VersionMismatch.FromSteam(steam, steam) != null ||
            VersionMismatch.FromRejection(same, "0.7.2") != null || VersionMismatch.FromRejection("", local) != null ||
            VersionMismatch.FromRejection("Room is full", local) != null ||
            VersionMismatch.FromRejection("Please update to the latest version in order to use matchmaking!", local) != null ||
            VersionMismatch.FromRejection($"Game version mismatch: {GameVersion.BuiltFor}", local) != null ||
            VersionMismatch.FromRejection(same + "\nThe lobby is full", local) != null) {
            throw new InvalidOperationException("An unrelated failure became a mod version prompt.");
        }
        if (!GameVersion.IsMissingApi(new Exception("wrapped", new MissingMethodException())) ||
            !GameVersion.IsMissingApi(new TypeLoadException()) || GameVersion.IsMissingApi(new IOException())) {
            throw new InvalidOperationException("Missing API diagnostics must depend on the exception, not the game version.");
        }
        CheckHandshake();
        Console.WriteLine("Mod handshake passed: both directions, older peers, mismatched builds and malformed headers.");
    }

    private static void CheckHandshake() {
        var current = ModVersion.HandshakeVersion;
        if (current == ModVersion.Short || current == $"{ModVersion.Short}-23mr") {
            throw new InvalidOperationException("The new connection format must be distinguishable from previous builds.");
        }

        foreach (var version in new[] { current, "0.123.456-123mr" }) {
            var hello = new ServerConnectionPacket();
            hello.SetSendingPacketData(ServerConnectionPacketId.ClientInfo, new ClientInfo {
                Username = "Guest", AuthKey = "identity", HandshakeVersion = version
            });
            var raw = new Packet();
            hello.CreatePacket(raw);
            var decoded = ReadGuest(raw);
            if (decoded.Username != "Guest" || decoded.AuthKey != "identity" || decoded.HandshakeVersion != version) {
                throw new InvalidOperationException("The client identity or version did not round-trip.");
            }
        }

        foreach (var withVersion in new[] { false, true }) {
            var raw = new Packet();
            raw.Write((byte) 1);
            raw.Write("Guest");
            raw.Write("identity");
            raw.Write((byte) (withVersion ? 1 : 0));
            if (withVersion) {
                raw.Write("SSMP version");
                raw.Write(current);
            }
            raw.Write((byte) 0);
            if (ReadGuest(raw).HandshakeVersion != null) {
                throw new InvalidOperationException("An old-format request was mistaken for a current handshake.");
            }
        }

        foreach (var version in new[] { current, $"{ModVersion.Short}-23mr" }) {
            var answer = new ClientConnectionPacket();
            answer.SetServerInfo(new ServerInfo {
                ConnectionResult = ServerConnectionResult.Accepted, HandshakeVersion = version,
                ServerSettingsUpdate = new ServerSettingsUpdate { ServerSettings = new ServerSettings() },
                PlayerInfos = [], WaitingForBoss = true
            });
            var raw = new Packet();
            answer.CreatePacket(raw);
            var received = ReadHost(raw.ToArray());
            if (version == current) {
                if (received.ConnectionResult != ServerConnectionResult.Accepted || !received.WaitingForBoss ||
                    !received.AuthoritativeHostSaves || !received.SupportsRoomTargets || received.HandshakeVersion != current) {
                    throw new InvalidOperationException("The waiting room lost its capabilities.");
                }
            } else if (received.ConnectionResult != ServerConnectionResult.RejectedOther ||
                       VersionMismatch.FromRejection(received.ConnectionRejectedMessage, current)?.Difference != VersionDifference.DifferentBuild) {
                throw new InvalidOperationException("A host with the wrong build admitted the client.");
            }
        }

        foreach (var result in new byte[] { 0, 1 }) {
            var legacy = ReadHost([1, result, 0, 0]);
            if (legacy.ConnectionResult != ServerConnectionResult.RejectedOther ||
                VersionMismatch.FromRejection(legacy.ConnectionRejectedMessage, current)?.Difference != VersionDifference.HostOlder) {
                throw new InvalidOperationException("An old host reply must be rejected before loading the roster.");
            }
        }

        var rejection = new ClientConnectionPacket();
        rejection.SetServerInfo(new ServerInfo {
            ConnectionResult = ServerConnectionResult.RejectedOther, ConnectionRejectedMessage = "Room is full"
        });
        var encoded = new Packet();
        rejection.CreatePacket(encoded);
        if (ReadHost(encoded.ToArray()).ConnectionRejectedMessage != "Room is full" ||
            new ClientConnectionPacket().ReadPacket(new Packet([2, 0])) ||
            new ServerConnectionPacket().ReadPacket(new Packet([2, 0])) ||
            new ClientConnectionPacket().ReadPacket(new Packet([.. encoded.ToArray(), 0]))) {
            throw new InvalidOperationException("Handshake rejection, reserved bit or trailing data handling failed.");
        }

        static ClientInfo ReadGuest(Packet raw) {
            var incoming = new ServerConnectionPacket();
            if (!incoming.ReadPacket(new Packet(raw.ToArray()))) throw new InvalidOperationException("Cannot read guest handshake.");
            return (ClientInfo) incoming.GetPacketData()[ServerConnectionPacketId.ClientInfo];
        }

        static ServerInfo ReadHost(byte[] bytes) {
            var incoming = new ClientConnectionPacket();
            if (!incoming.ReadPacket(new Packet(bytes)) || incoming.GetPacketData().Count != 1) {
                throw new InvalidOperationException("Only server info should be dispatched after applying capabilities.");
            }
            return (ServerInfo) incoming.GetPacketData()[ClientConnectionPacketId.ServerInfo];
        }
    }
}
