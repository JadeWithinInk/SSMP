namespace SSMP.Networking.Packet.Data;

/// <summary>
/// Packet data for a collection of individual packet data instances.
/// </summary>
/// <typeparam name="T">The type of the underlying packet data instances.</typeparam>
public class PacketDataCollection<T> : RawPacketDataCollection, IPacketData where T : IPacketData, new() {
    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        var length = (ushort) System.Math.Min(ushort.MaxValue, DataInstances.Count);

        packet.Write(length);

        for (var i = 0; i < length; i++) {
            DataInstances[i].WriteData(packet);
        }
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        var length = packet.ReadUShort();

        for (var i = 0; i < length; i++) {
            DataInstances.Add(ReadInstance(packet));
        }
    }

    internal virtual T ReadInstance(IPacket packet) {
        var instance = new T();
        instance.ReadData(packet);
        return instance;
    }
}
