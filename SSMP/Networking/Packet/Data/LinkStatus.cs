namespace SSMP.Networking.Packet.Data;

internal sealed class LinkStatus : IPacketData {
    public bool IsReliable => true;
    public bool DropReliableDataIfNewerExists => false;
    public ushort PlayerId { get; set; }
    public bool Stalled { get; set; }
    public int Seconds { get; set; }

    public void WriteData(IPacket packet) {
        packet.Write(PlayerId);
        packet.Write(Stalled);
        packet.Write(Seconds);
    }

    public void ReadData(IPacket packet) {
        PlayerId = packet.ReadUShort();
        Stalled = packet.ReadBool();
        Seconds = System.Math.Max(0, packet.ReadInt());
    }
}
