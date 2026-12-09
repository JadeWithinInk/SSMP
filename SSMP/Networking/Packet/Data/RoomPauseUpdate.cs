namespace SSMP.Networking.Packet.Data;

internal readonly record struct RoomPauseState(ulong Revision, bool IsPaused) {
    internal RoomPauseState Toggle(ulong observedRevision) =>
        observedRevision == Revision ? new RoomPauseState(Revision + 1, !IsPaused) : this;

    internal RoomPauseState Accept(RoomPauseState incoming) => incoming.Revision > Revision ? incoming : this;
}

internal sealed class RoomPauseUpdate : IOrderedStateUpdate {
    public bool IsReliable => true;
    public bool DropReliableDataIfNewerExists => true;
    public long OriginalOrder { get; set; }
    public RoomPauseState State { get; set; }

    public void WriteData(IPacket packet) {
        packet.Write(State.Revision);
        packet.Write(State.IsPaused);
    }

    public void ReadData(IPacket packet) {
        State = new RoomPauseState(packet.ReadULong(), packet.ReadBool());
    }
}

internal sealed class RoomPauseRequest : IOrderedStateUpdate {
    public bool IsReliable => true;
    public bool DropReliableDataIfNewerExists => true;
    public long OriginalOrder { get; set; }
    public ulong ObservedRevision { get; set; }

    public void WriteData(IPacket packet) => packet.Write(ObservedRevision);

    public void ReadData(IPacket packet) => ObservedRevision = packet.ReadULong();
}
