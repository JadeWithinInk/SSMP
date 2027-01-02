using System;
using System.Collections.Generic;
using SSMP.Logging;
using SSMP.Networking.Packet.Data;

namespace SSMP.Networking.Packet.Update;

/// <summary>
/// Abstract base class for the update packet.
/// </summary>
/// <typeparam name="TPacketId"></typeparam>
internal abstract class UpdatePacket<TPacketId> : BasePacket<TPacketId> where TPacketId : Enum {
    private const ushort ReservedResendCount = 0;
    internal const int MaxFrameLength = ushort.MaxValue + sizeof(ushort);
    private static readonly int ResendHeaderLength = MeasureResendHeader();

    private static int MeasureResendHeader() {
        var packet = new Packet();
        packet.Write((ushort) 0);
        WritePacketData(packet, new());
        return packet.Length;
    }

    internal bool NeedsNumberedResend(int frameLength) =>
        frameLength > MaxFrameLength - ResendHeaderLength && !ContainsResentData;

    /// <summary>
    /// The sequence number of this packet.
    /// </summary>
    public ushort Sequence { get; set; }

    public long ReceivedOrder { get; set; }
    internal ulong QuickEpoch { get; set; }

    internal abstract (TPacketId Player, TPacketId Save, TPacketId Hit) DirectUpdateIds { get; }
    internal Dictionary<TPacketId, IPacketData> SendingData => NormalPacketData;
    internal bool OrderedWithCoopEvents { get; set; }
    internal bool HasPayload => NormalPacketData.Count != 0 || ContainsResentData;

    internal bool HasCoopEvents {
        get {
            foreach (var data in NormalPacketData.Values) {
                if (data is ServerPlayerEnterScene or ServerPlayerLeaveScene or ClientPlayerAlreadyInScene or HostTransfer or
                    PacketDataCollection<PlayerConnect> { DataInstances.Count: > 0 } or
                    PacketDataCollection<ClientPlayerDisconnect> { DataInstances.Count: > 0 } or
                    PacketDataCollection<ClientPlayerEnterScene> { DataInstances.Count: > 0 } or
                    PacketDataCollection<ClientPlayerLeaveScene> { DataInstances.Count: > 0 } or
                    PacketDataCollection<ClientPlayerRoom> { DataInstances.Count: > 0 } or
                    PacketDataCollection<CoopSaveUpdate> { DataInstances.Count: > 0 } or
                    PacketDataCollection<ChatMessage> { DataInstances.Count: > 0 } or
                    PacketDataCollection<BattleSceneUpdate> { DataInstances.Count: > 0 } or
                    PacketDataCollection<BossRoomUpdate> { DataInstances.Count: > 0 } or
                    PacketDataCollection<CoopHitUpdate> { DataInstances.Count: > 0 }) {
                    return true;
                }
            }

            return false;
        }
    }

    protected abstract bool IsConnectionData(TPacketId id);

    internal bool CrossesQuickLoad(TPacketId id, IPacketData data) =>
        IsConnectionData(id) || data is CoopSaveUpdate { Kind: CoopSaveUpdateKind.QuickSession };

    private Dictionary<TPacketId, IPacketData> KeepConnectionData(Dictionary<TPacketId, IPacketData> entries) {
        var kept = new Dictionary<TPacketId, IPacketData>();
        foreach (var (id, data) in entries) {
            if (IsConnectionData(id)) {
                kept.Add(id, data);
            } else if (data is PacketDataCollection<CoopSaveUpdate> saves) {
                var control = new PacketDataCollection<CoopSaveUpdate>();
                control.DataInstances.AddRange(saves.DataInstances.FindAll(item => CrossesQuickLoad(id, item)));
                if (control.DataInstances.Count > 0) {
                    kept.Add(id, control);
                }
            }
        }
        return kept;
    }

    internal void ChangeQuickEpoch(ulong epoch) {
        var kept = KeepConnectionData(NormalPacketData);
        NormalPacketData.Clear();
        foreach (var (id, value) in kept) {
            NormalPacketData.Add(id, value);
        }
        if (_resendPacketData != null) {
            foreach (var sequence in new List<ushort>(_resendPacketData.Keys)) {
                var controls = KeepConnectionData(_resendPacketData[sequence]);
                if (controls.Count > 0) {
                    _resendPacketData[sequence] = controls;
                } else {
                    _resendPacketData.Remove(sequence);
                }
            }
        }
        QuickEpoch = epoch;
    }

    /// <summary>
    /// The acknowledgement number of this packet.
    /// </summary>
    public ushort Ack { get; set; }

    /// <summary>
    /// Bit i acknowledges sequence number (Ack - i - 1).
    /// </summary>
    public ulong AckField { get; set; }

    /// <summary>
    /// What the numbering of the packets with ordered reliable data says (see <see cref="ReliableNumbering"/>).
    /// </summary>
    public NumberingFlags Numbering { get; private set; }

    /// <summary>
    /// The number of this packet among the packets of its sender that carry reliable data, when
    /// <see cref="Numbering"/> says it is one of them; in a packet without reliable data that went through the
    /// numbering, the number of the last one that its sender sent.
    /// </summary>
    public ushort ReliableNumber { get; private set; }

    /// <summary>
    /// The number of the last packet with reliable data that the sender of this one took in from the other side, in
    /// the order they were sent, when <see cref="Numbering"/> says the packet went through the numbering.
    /// </summary>
    public ushort ReliableAck { get; private set; }

    /// <summary>
    /// Whether <see cref="ReadPacket"/> read the headers of this packet, its numbering among them, but not the rest of
    /// it. On a transport whose packets with reliable data are numbered, it is still taken in by its number, so that
    /// what came after it does not wait for it, and nothing of it is handled (UpdateManager.TakeInOrder).
    /// </summary>
    public bool OnlyHeadersRead { get; private set; }

    /// <summary>
    /// Where the numbering of reliable data is in the packet that <see cref="CreatePacket"/> made last, counted from
    /// its start, so that it can be written there once it is known (see <see cref="ReliableNumbering.Stamp"/>).
    /// </summary>
    public int ReliableHeaderAt { get; private set; }

    /// <summary>
    /// Resend packet data indexed by sequence number it originates from.
    /// </summary>
    private Dictionary<ushort, Dictionary<TPacketId, IPacketData>>? _resendPacketData;

    public bool ContainsResentData => _resendPacketData is { Count: > 0 };

    internal void DropPendingResends() {
        _resendPacketData = null;
        ResendGeneration = 0;
        CachedAllPacketData = null;
    }

    /// <summary>
    /// How many packets in a row the data that this one sends again was lost with.
    /// </summary>
    internal int ResendGeneration { get; private set; }

    public IOrderedStateUpdate LatestOrderedState(TPacketId id, IOrderedStateUpdate update) {
        if (FindLatestStateResend(id, out var sequence) is { } resent) {
            resent.OriginalOrder = ReceivedOrder + ReceivedSequenceWindow.SequenceOffset(sequence, Sequence);
            return resent;
        }

        update.OriginalOrder = ReceivedOrder;
        return update;
    }

    private IOrderedStateUpdate? FindLatestStateResend(TPacketId id, out ushort sequence) {
        sequence = Sequence;
        if (NormalPacketData.ContainsKey(id) || _resendPacketData == null) {
            return null;
        }

        IOrderedStateUpdate? latest = null;
        var latestOffset = int.MinValue;
        foreach (var (source, data) in _resendPacketData) {
            if (!data.TryGetValue(id, out var value) || value is not IOrderedStateUpdate ordered) {
                continue;
            }

            var offset = ReceivedSequenceWindow.SequenceOffset(source, Sequence);
            if (offset > latestOffset) {
                latest = ordered;
                latestOffset = offset;
                sequence = source;
            }
        }

        return latest;
    }

    /// <summary>
    /// Write header info into the given packet (sequence number, acknowledgement number and ack field).
    /// </summary>
    /// <param name="packet">The packet to write the header info into.</param>
    private void WriteHeaders(Packet packet) {
        packet.Write(Sequence);
        packet.Write(Ack);
        packet.Write(AckField);

        // Written as nothing here and filled in once the packet is made, when it is known whether it carries reliable
        // data at all (UpdateManager.CreateAndSendPacket)
        ReliableHeaderAt = packet.Length;
        packet.Write((byte) NumberingFlags.None);
        packet.Write((ushort) 0);
        packet.Write((ushort) 0);
    }

    /// <summary>
    /// Read header info from the given packet (sequence number, acknowledgement number and ack field).
    /// </summary>
    /// <param name="packet">The packet to read header info from.</param>
    private void ReadHeaders(Packet packet) {
        Sequence = packet.ReadUShort();
        Ack = packet.ReadUShort();
        AckField = packet.ReadULong();
        Numbering = (NumberingFlags) packet.ReadByte();
        ReliableNumber = packet.ReadUShort();
        ReliableAck = packet.ReadUShort();
    }

    /// <inheritdoc />
    public override void CreatePacket(Packet packet) => WriteUpdate(packet, allowSplit: false);

    internal bool WriteUpdate(Packet packet, bool allowSplit, bool skipResends = false) {
        WriteHeaders(packet);

        base.CreatePacket(packet);

        if (!skipResends && _resendPacketData is { Count: > 0 } packetResends) {
            WriteResends(packet, packetResends);
        } else {
            packet.Write((ushort) 0);
        }

        packet.Write(ReservedResendCount);

        if (QuickEpoch != 0) {
            packet.Write(QuickEpoch);
        }

        // The length goes in front of everything, which moves the numbering of reliable data along with the rest
        var unprefixed = packet.Length;
        if (allowSplit && unprefixed > ushort.MaxValue) {
            return false;
        }
        packet.WriteLength();
        ReliableHeaderAt += packet.Length - unprefixed;
        return true;
    }

    internal IEnumerable<T> TakeResends<T>() where T : UpdatePacket<TPacketId>, new() {
        if (_resendPacketData == null) {
            yield break;
        }

        foreach (var (sequence, data) in _resendPacketData) {
            yield return new T {
                QuickEpoch = QuickEpoch,
                ResendGeneration = ResendGeneration,
                OrderedWithCoopEvents = OrderedWithCoopEvents,
                _resendPacketData = new() { [sequence] = data }
            };
        }
        _resendPacketData = null;
    }

    private void WriteResends(
        Packet packet,
        Dictionary<ushort, Dictionary<TPacketId, IPacketData>> resends
    ) {
        var resendCount = System.Math.Min(resends.Count, ushort.MaxValue);
        if (resendCount < resends.Count) {
            Logger.Error("Length of resend packet data dictionary does not fit in ushort");
        }

        packet.Write((ushort) resendCount);
        foreach (var (sequence, data) in resends) {
            if (resendCount-- == 0) {
                break;
            }

            packet.Write(sequence);
            WritePacketData(packet, data);
            ContainsReliableData = true;
        }
    }

    /// <inheritdoc />
    public override bool ReadPacket(Packet packet) {
        // TODO: maybe get rid of exception catching in packet reading and rely on bool return values for all
        // packet reading methods (including Packet class)
        try {
            ReadHeaders(packet);
        } catch (Exception e) {
            WarnUnreadable("its headers", e);
            return false;
        }

        if (!base.ReadPacket(packet)) {
            return false;
        }

        try {
            // Read the length of the resend data
            var resendLength = packet.ReadUShort();

            while (resendLength-- > 0) {
                // Read the sequence number of the packet it was lost from
                var seq = packet.ReadUShort();

                // Create a new dictionary for the packet data and read the data from the packet into it
                var packetData = new Dictionary<TPacketId, IPacketData>();
                ReadPacketData(packet, packetData);
                OnReadResend(seq, packetData);

                // Input the data into the resend dictionary keyed by its sequence number
                (_resendPacketData ??= new())[seq] = packetData;
            }

            if (packet.ReadUShort() != ReservedResendCount) {
                throw new FormatException("Invalid reserved resend count");
            }

            QuickEpoch = packet.RemainingBytes switch {
                0 => 0,
                sizeof(ulong) => packet.ReadULong(),
                _ => throw new FormatException("Invalid quick-load epoch trailer")
            };
        } catch (Exception e) {
            DiscardPayload();
            WarnUnreadable("its resent data", e);
            return false;
        }

        // Received updates are consumed once, so only resends need a merged copy.
        if (!ContainsResentData) {
            CachedAllPacketData = NormalPacketData;
        }

        return true;
    }

    protected override void DiscardPayload() {
        base.DiscardPayload();
        _resendPacketData = null;
        OnlyHeadersRead = true;
    }

    protected virtual void OnReadResend(ushort sequence, Dictionary<TPacketId, IPacketData> data) { }

    /// <summary>
    /// Set the reliable packet data contained in the lost packet as resend data in this one.
    /// </summary>
    /// <param name="lostPacket">The update packet instance that was lost.</param>
    public void SetLostReliableData(UpdatePacket<TPacketId> lostPacket) {
        ResendGeneration = System.Math.Max(
            ResendGeneration,
            lostPacket.ContainsResentData ? lostPacket.ResendGeneration + 1 : 1
        );
        var current = lostPacket.QuickEpoch == QuickEpoch;
        var normal = lostPacket.NormalPacketData;
        KeepReliableData(lostPacket.Sequence, current ? normal : KeepConnectionData(normal));
        if (lostPacket._resendPacketData != null) {
            foreach (var (sequence, data) in lostPacket._resendPacketData) {
                KeepReliableData(sequence, current ? data : KeepConnectionData(data));
            }
        }
    }

    private void KeepReliableData(ushort sequence, Dictionary<TPacketId, IPacketData> data) {
        foreach (var entry in data) {
            var id = entry.Key;
            var value = entry.Value;
            if (!value.IsReliable) {
                continue;
            }
            if (value.DropReliableDataIfNewerExists && NormalPacketData.TryGetValue(id, out var newer)) {
                if (value is not PacketDataCollection<ClientPlayerRoom> rooms ||
                    newer is not PacketDataCollection<ClientPlayerRoom> currentRooms) {
                    continue;
                }
                var remaining = new PacketDataCollection<ClientPlayerRoom>();
                foreach (ClientPlayerRoom room in rooms.DataInstances) {
                    if (!currentRooms.DataInstances.Exists(item => ((ClientPlayerRoom) item).Id == room.Id)) {
                        remaining.DataInstances.Add(room);
                    }
                }
                if (remaining.DataInstances.Count == 0) {
                    continue;
                }
                value = remaining;
            }

            var resends = _resendPacketData ??= new();
            if (!resends.TryGetValue(sequence, out var original)) {
                resends[sequence] = original = new();
            }
            original.TryAdd(id, value);
        }
    }

    public override Dictionary<TPacketId, IPacketData> GetPacketData() {
        if (CachedAllPacketData != null) {
            return CachedAllPacketData;
        }

        var combined = base.GetPacketData();
        if (_resendPacketData != null) {
            foreach (var resent in _resendPacketData.Values) {
                foreach (var (id, data) in resent) {
                    if (!combined.TryGetValue(id, out var existing)) {
                        combined[id] = data;
                    } else if (existing is RawPacketDataCollection current && data is RawPacketDataCollection older) {
                        current.DataInstances.AddRange(older.DataInstances);
                    }
                }
            }
        }

        CachedAllPacketData = combined;
        return combined;
    }

    /// <summary>
    /// Drops what was taken in before, by the sequence numbers taken in so far, which it adds to: resends of a packet
    /// that arrived itself or that an earlier packet sent again, and the reliable data of this packet when it arrives
    /// a second time or after a resend of it. Without the second, a resend that was itself sent again, or a packet
    /// that came late, had its reliable data taken in twice.
    /// </summary>
    public void DropDeliveredData(SequenceHistory delivered) {
        if ((Numbering & NumberingFlags.Numbered) == 0 && delivered.Mark(Sequence) == SequenceMark.Seen) {
            DropReliable();
        }

        if (_resendPacketData is not { Count: > 0 }) {
            return;
        }

        foreach (var sequence in new List<ushort>(_resendPacketData.Keys)) {
            if (delivered.Mark(sequence) == SequenceMark.Seen) {
                _resendPacketData.Remove(sequence);
            }
        }
    }

    private void DropReliable() {
        List<TPacketId>? reliable = null;
        foreach (var (key, value) in NormalPacketData) {
            if (value.IsReliable) {
                (reliable ??= []).Add(key);
            }
        }

        if (reliable == null) {
            return;
        }

        foreach (var key in reliable) {
            NormalPacketData.Remove(key);
        }
    }
}

/// <summary>
/// What the numbering of the packets with reliable data says in an update packet (see
/// <see cref="ReliableNumbering"/>).
/// </summary>
[Flags]
internal enum NumberingFlags : byte {
    /// <summary>
    /// A packet that did not go through the numbering, such as a slice.
    /// </summary>
    None = 0,

    /// <summary>
    /// The packet carries reliable data, and <see cref="UpdatePacket{TPacketId}.ReliableNumber"/> numbers it.
    /// </summary>
    Numbered = 1,

    /// <summary>
    /// The packet went through the numbering: <see cref="UpdatePacket{TPacketId}.ReliableAck"/> names the last packet
    /// with reliable data that the sender took in from the other side, in order (0 before any, as they are numbered
    /// from 1), and in a packet without reliable data, <see cref="UpdatePacket{TPacketId}.ReliableNumber"/> names the
    /// last one that the sender sent.
    /// </summary>
    TookIn = 2,

    /// <summary>
    /// The sender asks for the packets with reliable data after <see cref="UpdatePacket{TPacketId}.ReliableAck"/>
    /// again: a later one arrived before them, or the other side said a while ago that it sent more than the sender
    /// took in.
    /// </summary>
    AsksAgain = 4
}

/// <summary>
/// The numbering shared by reliable Steam updates and by legacy UDP updates that carry co-op events.
///
/// Such a transport still loses what it had not delivered when its link is opened anew
/// (UpdateManager.RenewStalledLink): on 10-17 the link went quiet for 21 s and was opened anew, and about 30 kB of
/// reliable data that the host had sent in that time never arrived, the death of the host's player among it, which
/// never showed on the other player's screen (USER "三令五申死掉要走可靠通道了", "你该修的是走可靠通道那一整批，
/// 断线重连该怎么办"). So each side numbers the packets it sends with reliable data, keeps them until the other side
/// says it took them in, sends them again when they may be lost, and takes in what arrives in the order it was sent,
/// each one once (UpdateManager.TakeInOrder). Every packet says how far the numbering of its sender went, so that a
/// side that lost the last ones before nothing more with reliable data came still asks for them.
/// </summary>
internal static class ReliableNumbering {
    /// <summary>
    /// Writes the numbering of reliable data into a packet as it is sent, where
    /// <see cref="UpdatePacket{TPacketId}.ReliableHeaderAt"/> says it goes.
    /// </summary>
    /// <param name="raw">The packet as it is sent.</param>
    /// <param name="at">Where the numbering goes in it.</param>
    /// <param name="flags">What the numbering says.</param>
    /// <param name="number">The number of the packet among those with reliable data.</param>
    /// <param name="ack">The number of the last packet with reliable data taken in from the other side.</param>
    public static void Stamp(byte[] raw, int at, NumberingFlags flags, ushort number, ushort ack) {
        raw[at] = (byte) flags;
        raw[at + 1] = (byte) number;
        raw[at + 2] = (byte) (number >> 8);
        raw[at + 3] = (byte) ack;
        raw[at + 4] = (byte) (ack >> 8);
    }
}
