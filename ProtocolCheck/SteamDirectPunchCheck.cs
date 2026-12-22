extern alias production;

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using production::SSMP.Networking.Transport.SteamRelay;
using production::SSMP.Networking.Transport.UDP;

namespace ProtocolCheck;

internal static class SteamDirectPunchCheck {
    public static void Run() {
        CheckAwaitPunch();
        CheckPreferredPort();
        CheckRemappedHost();
        Console.WriteLine("Steam direct punch passed: remapped hosts, foreign punches, silence and the preferred port.");
    }

    private static void CheckAwaitPunch() {
        var punch = SteamDirectProtocol.WritePunch();
        using var guest = Loopback();
        using var announced = Loopback();
        using var mapped = Loopback();
        using var stranger = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        stranger.Bind(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
        var guestEnd = guest.LocalEndPoint!;
        var announcedEnd = (IPEndPoint) announced.LocalEndPoint!;

        mapped.SendTo(new byte[punch.Length], guestEnd);
        stranger.SendTo(punch, guestEnd);
        Check(Await(300).Equals(announcedEnd), "Followed a stranger's address or a datagram that is no punch.");
        Check(announced.Available > 0, "Did not open the way to the announced endpoint while waiting.");

        stranger.SendTo(punch, guestEnd);
        mapped.SendTo(punch, guestEnd);
        Check(Await(2000).Equals(mapped.LocalEndPoint), "Did not learn the port that the host really answers from.");

        announced.SendTo(punch, guestEnd);
        var clock = Stopwatch.StartNew();
        Check(Await(5000).Equals(announcedEnd) && clock.ElapsedMilliseconds < 2500,
            "Kept waiting once the announced port had answered.");

        IPEndPoint Await(int timeout) =>
            UdpCandidateSocket.AwaitPunch(guest, announcedEnd, punch, SteamDirectProtocol.IsPunch, timeout);
    }

    private static void CheckPreferredPort() {
        using var probe = UdpCandidateSocket.Bind(AddressFamily.InterNetwork)!;
        var port = ((IPEndPoint) probe.LocalEndPoint!).Port;
        using (var fallback = UdpCandidateSocket.BindPreferred(AddressFamily.InterNetwork, port)) {
            Check(fallback?.LocalEndPoint is IPEndPoint other && other.Port != port,
                "A taken port must fall back to a free one.");
        }
        probe.Dispose();
        using var preferred = UdpCandidateSocket.BindPreferred(AddressFamily.InterNetwork, port);
        Check(preferred?.LocalEndPoint is IPEndPoint own && own.Port == port, "Did not take the preferred port.");
        using var free = UdpCandidateSocket.BindPreferred(AddressFamily.InterNetwork, null);
        Check(free != null, "Without a preferred port any free one will do.");
    }

    private static void CheckRemappedHost() {
        var listening = UdpCandidateSocket.Bind(AddressFamily.InterNetwork)!;
        var serverPort = ((IPEndPoint) listening.LocalEndPoint!).Port;
        var server = new UdpEncryptedTransportServer(true, (_, data, length) => SteamDirectProtocol.IsPunch(data, length));
        server.Start(serverPort, listening);

        using var advertised = Loopback();
        using var mapped = Loopback();
        using var inside = Loopback();
        inside.Connect(IPAddress.Loopback, serverPort);
        var guest = UdpCandidateSocket.Bind(AddressFamily.InterNetwork)!;
        var guestEnd = new IPEndPoint(IPAddress.Loopback, ((IPEndPoint) guest.LocalEndPoint!).Port);
        using var stop = new CancellationTokenSource();
        var nat = new Thread(() => {
            var buffer = new byte[2048];
            var punch = SteamDirectProtocol.WritePunch();
            var clock = Stopwatch.StartNew();
            var punchAt = 0L;
            while (!stop.IsCancellationRequested) {
                try {
                    if (clock.ElapsedMilliseconds >= punchAt) {
                        punchAt = clock.ElapsedMilliseconds + 100;
                        mapped.SendTo(punch, guestEnd);
                    }

                    var idle = true;
                    if (mapped.Available > 0) {
                        inside.Send(buffer, mapped.Receive(buffer), SocketFlags.None);
                        idle = false;
                    }
                    if (inside.Available > 0) {
                        mapped.SendTo(buffer, inside.Receive(buffer), SocketFlags.None, guestEnd);
                        idle = false;
                    }
                    if (idle) Thread.Sleep(1);
                } catch (SocketException) {
                    Thread.Sleep(1);
                }
            }
        }) { IsBackground = true };
        nat.Start();

        var link = new SteamDirectLink(Guid.NewGuid(), (_, _) => { }, () => { });
        try {
            Check(SteamDirectGuest.TryConnect(
                link, (IPEndPoint) advertised.LocalEndPoint!, server.CertificateFingerprint, guest
            ), "The guest kept talking to the advertised port while the host answered from another one.");
        } finally {
            link.Stop();
            stop.Cancel();
            nat.Join(1000);
            server.Stop();
        }
    }

    private static Socket Loopback() {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return socket;
    }

    private static void Check(bool passes, string message) {
        if (!passes) throw new InvalidOperationException(message);
    }
}
