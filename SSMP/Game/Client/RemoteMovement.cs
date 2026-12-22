using SSMP.Math;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client;

internal sealed class RemoteMovement {
    internal long EntryOrder { get; private set; } = long.MinValue;
    private long _positionOrder = long.MinValue;
    private long _scaleOrder = long.MinValue;

    internal Vector2 Position { get; private set; } = Vector2.Zero;
    internal bool Scale { get; private set; }

    internal bool MissingFrom(ushort id, ClientPlayerAlreadyInScene roster) =>
        EntryOrder < roster.OriginalOrder && roster.PlayerEnterSceneList.Count < byte.MaxValue &&
        !roster.PlayerEnterSceneList.Exists(entry => entry.Id == id) && !roster.Leaves(id);

    internal bool Enter(ClientPlayerEnterScene entry, bool present) {
        if (entry.OriginalOrder < EntryOrder || present && entry.OriginalOrder == EntryOrder) return false;
        EntryOrder = entry.OriginalOrder;
        if (EntryOrder > _positionOrder) Position = entry.Position;
        if (EntryOrder > _scaleOrder) Scale = entry.Scale;
        return true;
    }

    internal PlayerUpdateType Apply(PlayerUpdate update) {
        var fields = PlayerUpdateType.None;
        if (update.HasUpdate(PlayerUpdateType.Position) && Accept(update.ReceivedOrder, ref _positionOrder)) {
            Position = update.Position;
            fields |= PlayerUpdateType.Position;
        }
        if (update.HasUpdate(PlayerUpdateType.Scale) && Accept(update.ReceivedOrder, ref _scaleOrder)) {
            Scale = update.Scale;
            fields |= PlayerUpdateType.Scale;
        }
        return fields;
    }

    private bool Accept(long? order, ref long last) {
        if (order == null) return true;
        if (order < EntryOrder || order <= last) return false;
        last = order.Value;
        return true;
    }
}
