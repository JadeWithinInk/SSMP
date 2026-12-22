using System.Collections.Generic;
using System.Linq;

namespace SSMP.Game.Server;

/// <summary>The server owns the fight across scene-host transfers. A new connection never inherits a seat.</summary>
internal sealed class BossParty {
    internal readonly record struct Seat(ushort Id, uint Visit, string Scene);
    private sealed record Fight(ulong Number, string Scene, string Path, Seat[] Seats, bool Interrupted = false) {
        internal string Victory = "";
    }
    private readonly List<Fight> _fights = [];
    private readonly Dictionary<(Seat, string), ulong> _completed = new();
    private ulong _sequence;

    internal bool TracksVisits => Waiting || _completed.Count != 0;
    internal bool Waiting => _fights.Count > 0;

    internal ulong Request(Seat sender, string path, ushort[] peers, Seat[] players) {
        if (sender.Scene.Length == 0 || path.Length == 0 || !players.Contains(sender)) {
            return 0;
        }
        if (_completed.TryGetValue((sender, path), out var done)) {
            return done;
        }
        var fight = _fights.Find(f => f.Scene == sender.Scene && f.Path == path);
        if (fight != null) {
            return fight.Seats.Contains(sender) ? fight.Number : 0;
        }
        if (players.Length < 2 || peers.Length != players.Length - 1 ||
            players.Any(seat => seat.Scene != sender.Scene) ||
            !new HashSet<ushort>(peers).SetEquals(players.Where(seat => seat.Id != sender.Id).Select(seat => seat.Id))) {
            return 0;
        }
        _fights.Add(new Fight(++_sequence, sender.Scene, path, players));
        return _sequence;
    }

    internal bool Includes(ulong number, Seat player, string? path = null) =>
        _fights.Any(fight => fight.Number == number && (path == null || path == fight.Path) && fight.Seats.Contains(player));

    internal bool CanReplay(ulong number, Seat player) => number == 0 || Includes(number, player) ||
        _completed.Any(entry => entry.Key.Item1 == player && entry.Value == number);

    internal IEnumerable<(string Path, ulong Number, string Victory)> Resume(Seat player) {
        foreach (var fight in _fights) {
            var index = System.Array.FindIndex(fight.Seats, seat => seat.Id == player.Id);
            if (!fight.Interrupted && fight.Scene == player.Scene && index >= 0 && fight.Seats[index] != player) {
                fight.Seats[index] = player;
                yield return (fight.Path, fight.Number, fight.Victory);
            }
        }
    }

    internal void Finish(Seat sender, ulong number, Seat[] remaining, string victory = "") {
        var fight = _fights.Find(f => f.Number == number && f.Seats.Contains(sender));
        if (fight == null) {
            return;
        }
        if (fight.Victory.Length == 0) fight.Victory = victory;
        _completed[(sender, fight.Path)] = number;
        Prune(remaining);
    }

    internal void Leave(ushort id, Seat[] remaining, bool disconnected) {
        foreach (var key in _completed.Keys.Where(k => !remaining.Contains(k.Item1)).ToArray()) {
            _completed.Remove(key);
        }
        if (disconnected) {
            for (var i = 0; i < _fights.Count; i++) {
                var fight = _fights[i];
                if (fight.Seats.Any(s => s.Id == id)) {
                    _fights[i] = fight with { Seats = fight.Seats.Where(s => s.Id != id).ToArray(), Interrupted = true };
                }
            }
        }
        Prune(remaining);
    }

    internal void Prune(Seat[] remaining) {
        _fights.RemoveAll(fight => !fight.Seats.Any(seat => remaining.Contains(seat) &&
            !_completed.ContainsKey((seat, fight.Path))));
    }

    internal void Clear() {
        _completed.Clear();
        _fights.Clear();
    }
}
