using System;
using System.Collections.Generic;
using SSMP.Logging;
using SSMP.Networking.Packet.Data;

namespace SSMP.Networking.Packet;

/// <summary>
/// Abstract base class for the packets containing structured packet data.
/// </summary>
/// <typeparam name="TPacketId">The enum type for packet IDs in this packet.</typeparam>
internal abstract class BasePacket<TPacketId> where TPacketId : Enum {
    private const byte ReservedPacketByte = 0;

    // ReSharper disable once StaticMemberInGenericType
    /// <summary>
    /// Every packet ID, in the order of their values, which is the order of the bits of the flag in front of the data
    /// and of the data after it. Asked of the enum once: each time costs a new array and every value boxed, and it was
    /// asked for every packet that was read or written.
    /// </summary>
    private static readonly TPacketId[] PacketIds = (TPacketId[]) Enum.GetValues(typeof(TPacketId));

    /// <summary>
    /// Normal non-resend packet data.
    /// </summary>
    protected readonly Dictionary<TPacketId, IPacketData> NormalPacketData = new();

    /// <summary>
    /// The combination of normal and resent packet data cached in case it needs to be queried multiple times.
    /// </summary>
    protected Dictionary<TPacketId, IPacketData>? CachedAllPacketData;

    /// <summary>
    /// Whether this packet contains data that needs to be reliable.
    /// </summary>
    public bool ContainsReliableData { get; protected set; }

    /// <summary>
    /// Write the given dictionary of normal or resent packet data into the given raw packet instance.
    /// </summary>
    /// <param name="packet">The packet to write into.</param>
    /// <param name="packetData">Dictionary of packet data to write.</param>
    /// <returns>true if any of the data written was reliable; otherwise false.</returns>
    protected static bool WritePacketData(
        Packet packet,
        Dictionary<TPacketId, IPacketData> packetData
    ) {
        var keySpaceSize = (byte) PacketIds.Length;

        // Keep track of the bit flag in an unsigned long, which is the largest integer implicit type allowed
        ulong idFlag = 0;
        // Also keep track of the value of the current bit in an unsigned long
        ulong currentTypeValue = 1;

        foreach (var key in PacketIds) {
            // Update the bit in the flag if the current value is included in the dictionary
            if (packetData.ContainsKey(key)) {
                idFlag |= currentTypeValue;
            }

            // Always increase the current bit
            currentTypeValue *= 2;
        }

        // Based on the size of the values space, we cast to the smallest primitive that can hold the flag
        // and write it to the packet
        if (keySpaceSize <= 8) {
            packet.Write((byte) idFlag);
        } else if (keySpaceSize <= 16) {
            packet.Write((ushort) idFlag);
        } else if (keySpaceSize <= 32) {
            packet.Write((uint) idFlag);
        } else if (keySpaceSize <= 64) {
            packet.Write(idFlag);
        }

        // Let each individual piece of packet data write themselves into the packet
        // and keep track of whether any of them need to be reliable
        var containsReliableData = false;
        // We loop over the possible IDs in the order from the given array to make it
        // consistent between server and client
        foreach (var key in PacketIds) {
            if (packetData.TryGetValue(key, out var iPacketData)) {
                iPacketData.WriteData(packet);

                if (iPacketData.IsReliable) {
                    containsReliableData = true;
                }
            }
        }

        return containsReliableData;
    }

    /// <summary>
    /// Read raw data from the given packet into the given packet data dictionary.
    /// </summary>
    /// <param name="packet">The raw packet instance to read from.</param>
    /// <param name="packetData">The dictionary of packet data to write the read data into.</param>
    protected void ReadPacketData(
        Packet packet,
        Dictionary<TPacketId, IPacketData> packetData
    ) {
        // Figure out the size of the packet ID enum
        var packetIdSize = (byte) PacketIds.Length;

        // Read the byte flag representing which packets are included in this update
        // The number of bytes we read is dependent on the size of the enum
        ulong dataPacketIdFlag = 0;
        if (packetIdSize <= 8) {
            dataPacketIdFlag = packet.ReadByte();
        } else if (packetIdSize <= 16) {
            dataPacketIdFlag = packet.ReadUShort();
        } else if (packetIdSize <= 32) {
            dataPacketIdFlag = packet.ReadUInt();
        } else if (packetIdSize <= 64) {
            dataPacketIdFlag = packet.ReadULong();
        }

        // Keep track of value of current bit
        ulong currentTypeValue = 1;

        foreach (var packetId in PacketIds) {
            // If this bit was set in our flag, we add the type to the list
            if ((dataPacketIdFlag & currentTypeValue) != 0) {
                var iPacketData = InstantiatePacketDataFromId(packetId);
                iPacketData.ReadData(packet);

                packetData[packetId] = iPacketData;
            }

            // Increase the value of current bit
            currentTypeValue *= 2;
        }
    }

    /// <summary>
    /// Takes the data that cannot be written into a packet out of this one, and says what it was. Only that is lost:
    /// the rest of what was to be sent still goes.
    /// </summary>
    /// <returns>The IDs of the data taken out.</returns>
    internal List<TPacketId> DropUnwritableData() {
        var dropped = new List<TPacketId>();
        foreach (var pair in new List<KeyValuePair<TPacketId, IPacketData>>(NormalPacketData)) {
            try {
                pair.Value.WriteData(new Packet());
            } catch (Exception) {
                NormalPacketData.Remove(pair.Key);
                dropped.Add(pair.Key);
            }
        }

        if (dropped.Count > 0) {
            CachedAllPacketData = null;
        }

        return dropped;
    }

    /// <summary>
    /// Create a raw packet out of the data contained in this class by writing to the given packet.
    /// </summary>
    /// <param name="packet">The packet instance to write the data to.</param>
    public virtual void CreatePacket(Packet packet) {
        // Write the normal packet data into the packet and keep track of whether this packet contains reliable data
        // now
        ContainsReliableData = WritePacketData(packet, NormalPacketData);
        packet.Write(ReservedPacketByte);
    }

    /// <summary>
    /// Read the raw packet contents into easy to access dictionaries.
    /// </summary>
    /// <param name="packet">The packet instance to read the data from.</param>
    /// <returns>False if the packet cannot be successfully read due to malformed data; otherwise true.</returns>
    public virtual bool ReadPacket(Packet packet) {
        try {
            // Read the normal packet data from the packet
            ReadPacketData(packet, NormalPacketData);
            if (packet.ReadByte() != ReservedPacketByte) {
                throw new FormatException("Invalid reserved packet byte");
            }
        } catch (Exception e) {
            DiscardPayload();
            WarnUnreadable("its data", e);
            return false;
        }

        return true;
    }

    protected virtual void DiscardPayload() {
        NormalPacketData.Clear();
        CachedAllPacketData = null;
    }

    /// <summary>
    /// When an unreadable packet was last reported, and how many have gone unreported since.
    /// </summary>
    private static DateTime _unreadableToldAt = DateTime.MinValue;

    /// <summary>
    /// How many unreadable packets have gone unreported since the last report.
    /// </summary>
    private static int _unreadableUntold;

    /// <summary>
    /// Says that a packet that arrived could not be read and was dropped whole, reliable data and all - at most once
    /// every few seconds, with how many more there were. Said only to the debug log, a link that dropped every packet
    /// this way looked in the log exactly like one that carried nothing at all.
    /// </summary>
    /// <param name="what">What of the packet could not be read.</param>
    /// <param name="e">Why.</param>
    internal static void WarnUnreadable(string what, Exception e) {
        var now = DateTime.UtcNow;
        if ((now - _unreadableToldAt).TotalSeconds < 5) {
            _unreadableUntold++;
            return;
        }

        var more = _unreadableUntold > 0 ? $" ({_unreadableUntold} more since the last one said)" : "";
        _unreadableToldAt = now;
        _unreadableUntold = 0;
        Logger.Warn($"A packet that arrived was dropped, because {what} could not be read{more}:\n{e}");
    }

    /// <summary>
    /// Tries to get packet data that is going to be sent with the given packet ID.
    /// </summary>
    /// <param name="packetId">The packet ID to try and get.</param>
    /// <param name="packetData">Variable to store the retrieved data in. Null if this method returns false.</param>
    /// <returns>true if the packet data exists and will be stored in the packetData variable; otherwise
    /// false.</returns>
    public bool TryGetSendingPacketData(TPacketId packetId, out IPacketData packetData) {
        if (!NormalPacketData.TryGetValue(packetId, out packetData)) {
            return false;
        }

        // Got to be added to, like one that was just set
        if (ReliableDataSet != null && MayHoldReliableData(packetId) &&
            packetData is RawPacketDataCollection { IsReliable: false }) {
            ReliableDataSet();
        }

        return true;
    }

    /// <summary>
    /// Sets the given packetData with the given packet ID for sending.
    /// </summary>
    /// <param name="packetId">The packet ID to set data for.</param>
    /// <param name="packetData">The packet data to set.</param>
    public void SetSendingPacketData(TPacketId packetId, IPacketData packetData) {
        NormalPacketData[packetId] = packetData;

        // A collection is set empty and filled after, so whether it is reliable shows only once it is looked at again
        if (ReliableDataSet != null && (packetData is RawPacketDataCollection { IsReliable: false }
                ? MayHoldReliableData(packetId)
                : packetData.IsReliable)) {
            ReliableDataSet();
        }
    }

    /// <summary>
    /// Called when data is set for sending that is reliable, or a collection is set or got that reliable data may yet
    /// be added to, for the update manager that sends this packet to send it early if it holds reliable data then
    /// (<see cref="HoldsReliableData"/>).
    /// </summary>
    internal Action? ReliableDataSet { get; set; }

    /// <summary>
    /// Whether the data set for sending has reliable data among it.
    /// </summary>
    internal bool HoldsReliableData {
        get {
            foreach (var packetData in NormalPacketData.Values) {
                if (packetData.IsReliable) {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Whether a collection with the given packet ID can come to hold reliable data.
    /// </summary>
    protected virtual bool MayHoldReliableData(TPacketId packetId) => true;

    /// <summary>
    /// Get all normal and resent packet data.
    /// </summary>
    /// <returns>A dictionary containing packet IDs mapped to packet data.</returns>
    public virtual Dictionary<TPacketId, IPacketData> GetPacketData() => new(NormalPacketData);

    /// <summary>
    /// Get an instantiation of IPacketData for the given packet ID.
    /// </summary>
    /// <param name="packetId">The packet ID to get an instance for.</param>
    /// <returns>A new instance of IPacketData.</returns>
    protected abstract IPacketData InstantiatePacketDataFromId(TPacketId packetId);
}
