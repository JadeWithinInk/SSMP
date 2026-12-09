using System;

namespace SSMP.Game.Settings;

internal enum RoomEntry { Steam, RoomCode, Direct }

internal sealed class LastRoom {
    public RoomEntry Entry { get; set; }
    public ulong SteamLobby { get; set; }
    public ulong SteamHost { get; set; }
    public string Destination { get; set; } = "";
    public int Port { get; set; }
    public string HostKey { get; set; } = "";
    public string HostName { get; set; } = "";
    public int Slot { get; set; }

    internal bool CanReturn => Slot is >= 1 and <= 4 && Entry switch {
        RoomEntry.Steam => SteamHost != 0 && SteamLobby != 0,
        RoomEntry.RoomCode => !string.IsNullOrWhiteSpace(Destination),
        RoomEntry.Direct => !string.IsNullOrWhiteSpace(Destination) && Port is > 0 and <= 65535,
        _ => false
    };

    internal bool SameEntry(LastRoom other) => Entry == other.Entry && Entry switch {
        RoomEntry.Steam => SteamHost != 0 && SteamHost == other.SteamHost,
        RoomEntry.RoomCode => string.Equals(Destination, other.Destination, StringComparison.OrdinalIgnoreCase),
        RoomEntry.Direct => Port == other.Port &&
                            string.Equals(Destination, other.Destination, StringComparison.OrdinalIgnoreCase),
        _ => false
    };
}

// A new instance for each join, including a manual join to the very same destination.
internal sealed class RoomJoin(LastRoom room, LastRoom? returning = null) {
    internal LastRoom Room { get; } = room;
    internal bool IsReturn => returning != null;
    internal bool AcceptsSteamOwner(ulong owner) => returning is not { SteamHost: > 0 } || returning.SteamHost == owner;
    private bool _ready;
    private bool _slotTaken;
    private bool _cancelled;

    internal bool CanSubmit => !_cancelled && _slotTaken && returning != null && SameHost(returning);
    internal void CancelAutomation() => _cancelled = true;
    internal bool SameHost(LastRoom saved) => Room.SameEntry(saved) &&
        Room.SteamHost == saved.SteamHost &&
        !string.IsNullOrEmpty(Room.HostKey) && Room.HostKey == saved.HostKey;

    internal LastRoom? PlayedSlot(int slot) {
        if (slot is < 1 or > 4) return null;
        Room.Slot = slot;
        return Room.CanReturn ? Room : null;
    }

    internal bool TakeReady() {
        if (_cancelled || _ready || returning is not { CanReturn: true } || !SameHost(returning)) return false;
        _ready = true;
        return true;
    }

    internal int TakeSlot() {
        if (_cancelled || !_ready || _slotTaken || returning == null || !SameHost(returning)) return 0;
        _slotTaken = true;
        return returning.Slot;
    }

    internal bool ShouldForget(LastRoom? saved, bool lost) => !lost && saved != null &&
        (saved == Room || SameHost(saved) || saved == returning && Room.SameEntry(saved) &&
            string.IsNullOrEmpty(Room.HostKey));
}
