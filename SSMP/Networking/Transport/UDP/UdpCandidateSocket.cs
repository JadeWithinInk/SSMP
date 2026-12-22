using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace SSMP.Networking.Transport.UDP;

internal static class UdpCandidateSocket {
    private const int SioUdpConnReset = -1744830452;
    private const int PollMicroseconds = 20000;
    private const int PunchInterval = 250;

    public static Socket? Bind(AddressFamily family, int port = 0) {
        Socket? socket = null;
        try {
            socket = new Socket(family, SocketType.Dgram, ProtocolType.Udp);
            var isV6 = family == AddressFamily.InterNetworkV6;
            if (isV6) socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.IPv6Only, true);
            socket.Bind(new IPEndPoint(isV6 ? IPAddress.IPv6Any : IPAddress.Any, port));
        } catch (Exception) {
            socket?.Dispose();
            return null;
        }

        try {
            socket.IOControl(SioUdpConnReset, [0, 0, 0, 0], null);
        } catch (Exception) {
            // Only Windows has this control.
        }
        return socket;
    }

    public static Socket? BindPreferred(AddressFamily family, int? port) =>
        (port is { } preferred ? Bind(family, preferred) : null) ?? Bind(family);

    /// <summary>
    /// Opens the way to a peer that punches toward this socket and returns where its datagrams really come from: a NAT
    /// that maps each destination anew sends them from another port than STUN saw. The announced endpoint if none came.
    /// </summary>
    public static IPEndPoint AwaitPunch(
        Socket socket, IPEndPoint announced, byte[] punch, Func<byte[], int, bool> isPunch, int timeout
    ) {
        EndPoint any = new IPEndPoint(
            announced.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0
        );
        var buffer = new byte[1500];
        var clock = Stopwatch.StartNew();
        var punchAt = 0L;
        while (clock.ElapsedMilliseconds < timeout) {
            if (clock.ElapsedMilliseconds >= punchAt) {
                punchAt = clock.ElapsedMilliseconds + PunchInterval;
                socket.SendTo(punch, announced);
            }

            if (!socket.Poll(PollMicroseconds, SelectMode.SelectRead)) continue;
            var source = any;
            int received;
            try {
                received = socket.ReceiveFrom(buffer, ref source);
            } catch (SocketException) {
                Thread.Sleep(5);
                continue;
            }
            if (source is IPEndPoint peer && peer.Address.Equals(announced.Address) && isPunch(buffer, received)) {
                return peer;
            }
        }
        return announced;
    }

    /// <summary>
    /// Asks STUN for the public mapping of a bound socket, reading replies on the calling thread so that nothing
    /// else reads the socket once this returns.
    /// </summary>
    public static IPEndPoint? Discover(Socket socket, CancellationToken cancellation) {
        var family = socket.AddressFamily;
        var discovery = new StunEndpointDiscovery((data, server) => socket.SendTo(data, server), family);
        var any = new IPEndPoint(family == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
        var buffer = new byte[1500];
        var mapped = discovery.DiscoverAsync(cancellation);
        // A socket closed under the request leaves it to fail by itself later.
        mapped.ContinueWith(
            static failed => _ = failed.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously
        );
        try {
            while (!mapped.IsCompleted) {
                if (!socket.Poll(PollMicroseconds, SelectMode.SelectRead)) continue;
                EndPoint source = any;
                int received;
                try {
                    received = socket.ReceiveFrom(buffer, ref source);
                } catch (SocketException) {
                    Thread.Sleep(5);
                    continue;
                }
                discovery.TryConsume((IPEndPoint) source, buffer, received);
            }
            return mapped.Status == TaskStatus.RanToCompletion ? mapped.Result : null;
        } catch (Exception e) when (e is ObjectDisposedException or SocketException or OperationCanceledException) {
            return null;
        }
    }
}
