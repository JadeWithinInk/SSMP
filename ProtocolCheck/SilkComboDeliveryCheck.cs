extern alias production;

using System.Numerics;
using production::SSMP.Game.Client.Save;
using production::SSMP.Networking;
using production::SSMP.Networking.Client;
using production::SSMP.Networking.Packet;
using production::SSMP.Networking.Packet.Data;
using production::SSMP.Networking.Packet.Update;
using production::SSMP.Networking.Server;

namespace ProtocolCheck;

internal static partial class CoopEventOrderCheck {
    internal static void CheckSilkComboDelivery() {
        foreach (var legacy in new[] { false, true }) {
            foreach (var grouped in new[] { false, true }) {
                CheckStitchDelivery(legacy, grouped);
            }
        }
    }

    private static void CheckStitchDelivery(bool legacy, bool grouped) {
        const string scene = "arena";
        var room = new HandoffRoom(legacy);
        using var host = room.Add("wind", scene, true);
        using var caster = room.Add("nails", scene);
        using var observer = room.Add("observer", scene);
        using var away = room.Add("elsewhere", "bench", true);
        var input = new ComboInput(ComboAction.Silk, 81, 7, 10, new(1, 2), true) { Nails = true };
        var hit = new NailContact(81, 7, 42, 2, new(3, 2), Vector2.UnitX);
        var live = new ComboShow(Guid.NewGuid(), ComboForm.DoubleStitch, ComboPhase.Live, 0,
            caster.Id, ComboWire.Self, input.Serial, 9, new(4, 2), hit.Point, hit.Direction, new(3, 2),
            DoubleStitch.Radius, DoubleStitch.Delay) { StitchIndex = hit.Index, StitchTarget = -37 };
        var burst = live with { Phase = ComboPhase.Burst, Duration = DoubleStitch.Fade };
        var context = $"legacy={legacy}, grouped={grouped}";

        room.Server.InternalServerSettings.CoopSilkCombos = false;
        Send(observer, [host, caster], input.Packet(11, scene, 1));
        room.Server.InternalServerSettings.CoopSilkCombos = true;
        Send(caster, [host, observer, away], input.Packet(11, scene, 1),
            hit.Packet(11, scene, 1, 10.2f), input.Packet(11, "bench", 1), live.Packet(11, scene, 1, 81, 1, 10.2f));
        var reports = ReadCombos(host);
        Require(reports.Count == 2 && reports.All(p => p.PlayerId == caster.Id && p.TargetId == host.Id) &&
            ComboInput.Read(reports[0], 11, scene, 1, out var cast) && cast == input &&
            reports[1].PlayTime == 10.2f && ComboWire.Valid(reports[1], 11, scene, 1) &&
            NailContact.Read(reports[1], out var contact) &&
            contact == hit, $"Expected only the enabled cast and contact at the scene host ({context}).");

        room.Players[away.Id].IsSceneHost = false;
        Send(host, [caster, observer, away], live.Packet(11, scene, 1, 90, 1, 10.2f),
            burst.Packet(11, scene, 1, 90, 2, 10.25f), input.Packet(11, scene, 1));
        foreach (var peer in new[] { caster, observer }) {
            var shows = ReadCombos(peer);
            var first = peer == caster ? ComboWire.Self : caster.Id;
            Require(shows is [{ Sequence: 1, PlayTime: 10.2f }, { Sequence: 2, PlayTime: 10.25f }] &&
                shows.All(p => p.PlayerId == host.Id && p.TargetId == peer.Id && p.Amounts is [1, 90, ..]) &&
                ComboShow.Read(shows[0], 11, scene, 1, out var open) && open == live &&
                ComboShow.Read(shows[1], 11, scene, 1, out var end) && end == burst &&
                end.Localize(peer.Id, host.Id) == (burst with { First = first, Second = host.Id }) &&
                !ComboShow.Read(shows[1], 11, scene, 2, out _),
                $"Wrong stitch order, cast identity or visit for {peer.Id} ({context}).");
        }
        Require(ReadCombos(away).Count == 0, $"Stitch crossed rooms ({context}).");

        void Send(NetServerClient from, NetServerClient[] targets, params CoopSaveUpdate[] updates) {
            var wire = new CapturingTransport(legacy);
            var sender = new ClientUpdateManager { Transport = wire, SupportsRoomTargets = grouped };
            var ids = targets.Select(target => target.Id).ToArray();
            foreach (var update in updates) {
                sender.SetCoopSaveUpdate(update, ids);
                Flush(sender);
            }
            Require(wire.Frames.Count == updates.Length, $"Stitch test needs separate packets ({context}).");
            foreach (var (frame, expected) in wire.Frames.Zip(updates)) {
                var packet = Read<ServerUpdatePacket, ServerUpdatePacketId>(frame).Single();
                var batch = (RawPacketDataCollection) packet.GetPacketData()[ServerUpdatePacketId.CoopSaveUpdate];
                var sent = batch.DataInstances.Cast<CoopSaveUpdate>().ToArray();
                Require(sent.All(p => p.Kind == CoopSaveUpdateKind.SilkCombo && p.Scene == expected.Scene &&
                        p.Part == expected.Part && p.PartCount == expected.PartCount && p.Sequence == expected.Sequence) &&
                    (grouped ? sent is [{ RoomTargets: { } members }] && members.SequenceEqual(ids)
                        : sent.All(p => p.RoomTargets == null) && sent.Select(p => p.TargetId).SequenceEqual(ids)),
                    $"Missing or misaddressed stitch uplink ({context}).");
            }
            foreach (var frame in OvertakeAndDuplicate(wire.Frames)) {
                room.Deliver(from, frame, () => {
                    foreach (var target in targets) Flush(target.UpdateManager);
                });
            }
        }

        List<CoopSaveUpdate> ReadCombos(NetServerClient peer) {
            var frames = ((CapturingTransport) peer.TransportClient).Frames;
            var packets = frames.SelectMany(Read<ClientUpdatePacket, ClientUpdatePacketId>)
                .Where(p => p.GetPacketData().ContainsKey(ClientUpdatePacketId.CoopSaveUpdate)).ToList();
            var count = peer == away ? 0 : 2;
            Require(packets.Count == count && packets.Select(p => p.Sequence).Distinct().Count() == count &&
                packets.All(p => p.GetPacketData()[ClientUpdatePacketId.CoopSaveUpdate] is RawPacketDataCollection {
                    DataInstances: [CoopSaveUpdate { Kind: CoopSaveUpdateKind.SilkCombo, RoomTargets: null }]
                }), $"Expected separate single-recipient stitch packets for {peer.Id} ({context}).");
            var dispatcher = new PendingDispatcher();
            var handlers = new PacketManager(dispatcher);
            var received = new List<CoopSaveUpdate>();
            handlers.RegisterClientUpdatePacketHandler<CoopSaveUpdate>(ClientUpdatePacketId.CoopSaveUpdate, update => {
                if (update.Kind == CoopSaveUpdateKind.SilkCombo) received.Add(update);
            });
            room.DispatchReplies(peer, handlers, dispatcher);
            return received;
        }
    }
}
