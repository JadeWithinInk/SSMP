using System.Collections.Generic;
using SSMP.Ui.Component;

namespace SSMP.Ui;

internal sealed class WaitingRoomRoster {
    private readonly List<(ushort Id, WaitingRoomMember Member)> _others = [];
    private string _local = "";

    internal void Open(string local) {
        _local = local;
        _others.Clear();
    }

    internal bool Join(ushort id, string name) {
        if (_others.Exists(player => player.Id == id)) return false;
        var index = _others.FindIndex(player => player.Member.Name == name);
        var arrival = (id, new WaitingRoomMember(name, false));
        if (index < 0) _others.Add(arrival);
        else _others[index] = arrival;
        return true;
    }

    internal bool Leave(ushort id) => _others.RemoveAll(player => player.Id == id) != 0;

    internal bool Ready(ushort id, bool ready) {
        var index = _others.FindIndex(player => player.Id == id);
        if (index < 0) return false;
        _others[index] = (id, new WaitingRoomMember(_others[index].Member.Name, ready));
        return true;
    }

    internal List<WaitingRoomMember> Members(bool localReady) {
        var members = new List<WaitingRoomMember>(_others.Count + 1) { new(_local, localReady) };
        foreach (var player in _others) members.Add(player.Member);
        return members;
    }
}
