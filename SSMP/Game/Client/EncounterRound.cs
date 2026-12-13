using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client;

internal sealed class EncounterRound(string scene, string id, ulong round, string name, string key) {
    private sealed class Peer(string name, string key) {
        internal readonly string Name = name;
        internal readonly string Key = key;
        internal ulong Round;
        internal int Damage;
        internal float Seconds;
        internal double ReceivedAt;
        internal bool Confirmed;
        internal bool Finished;
        internal bool Left;
        internal bool Reply;
    }

    internal const string Title = "Title";
    private readonly Dictionary<ushort, Peer> _peers = new();
    private readonly List<(string Name, double Dps, bool Local)> _rows = [];
    private double _elapsed;
    private double _sinceFinish;
    private double _sinceSend = 1;
    private double _sinceRefresh;
    private int _damage;
    private bool _dirty = true;
    private bool _ended;

    internal string Id { get; private set; } = id;
    internal bool Running => !_ended;
    internal bool Arena => Id.StartsWith("BattleScene:", StringComparison.Ordinal);
    internal float Opacity => (float) System.Math.Min(1d, System.Math.Max(0d, (8.5d - _sinceFinish) * 2d));
    internal IReadOnlyList<(string Name, double Dps, bool Local)> Rows => _rows;

    internal static bool CanEnterArena(bool started, bool lockedIn, int wave, bool ending) =>
        started && lockedIn && wave >= 0 && !ending;

    internal void Add(ushort player, string username, string saveKey) =>
        _peers.TryAdd(player, new Peer(username, saveKey));

    internal void Leave(ushort player) {
        if (_peers.TryGetValue(player, out var peer)) {
            peer.Left = true;
        }
    }

    internal void Promote(string path) {
        if (Running && !Arena && path != Title) {
            Id = path;
        }
    }

    internal void Record(int amount) {
        if (!Running || amount <= 0) return;
        _damage += System.Math.Min(amount, int.MaxValue - _damage);
        _dirty = true;
    }

    internal void Finish() {
        if (_ended) return;
        _ended = true;
        _dirty = true;
    }

    internal void Receive(CoopSaveUpdate update) {
        if (update.Kind != CoopSaveUpdateKind.EncounterDps || update.Scene != scene ||
            (update.ObjectPath != Id && Id != Title && update.ObjectPath != Title) ||
            !_peers.TryGetValue(update.PlayerId, out var peer) || peer.Left || update.Key == 0 ||
            update.Part > 1 || update.Amounts.Count != 1 || update.Amounts[0] < 0 ||
            !float.IsFinite(update.PlayTime) || update.PlayTime < 0 || update.PlayTime > 86400) {
            return;
        }

        // Each sender echoes the other side's round before its totals can count, even on a same-room retry.
        if (update.Sequence == 0) {
            if (!Running && peer.Round != 0 && peer.Round != update.Key) return;
            if (update.Key == peer.Round || !peer.Confirmed && update.Key > peer.Round) {
                peer.Round = update.Key;
                peer.Reply = true;
            }
            return;
        }

        if (update.Sequence != round || peer.Confirmed && peer.Round != update.Key ||
            update.Key < peer.Round || peer.Finished || update.PlayTime < peer.Seconds ||
            update.Amounts[0] < peer.Damage) return;

        peer.Reply |= !peer.Confirmed;
        peer.Round = update.Key;
        if (!peer.Confirmed || update.PlayTime > peer.Seconds) peer.ReceivedAt = _elapsed;
        peer.Seconds = update.PlayTime;
        peer.Confirmed = true;
        peer.Damage = update.Amounts[0];
        peer.Finished = update.Part == 1;
    }

    internal void Tick(float seconds, Action<CoopSaveUpdate> send, bool finish = false) {
        if (Running) _elapsed += seconds;
        else _sinceFinish += seconds;
        if (finish) Finish();

        _sinceSend += seconds;
        _sinceRefresh += seconds;
        var publish = _dirty && (_ended || _sinceSend >= .5d) || Running && _sinceSend >= 1d;
        if (publish) {
            _dirty = false;
            _sinceSend = 0;
        }

        // Use one clock for all rows. The same member leads on each client regardless of packet order.
        var leader = key;
        var duration = _elapsed;
        foreach (var (player, peer) in _peers) {
            if (peer.Left) continue;
            if (peer.Confirmed && peer.Key.Length > 0 && string.CompareOrdinal(peer.Key, leader) < 0 &&
                (Running || peer.Finished)) {
                leader = peer.Key;
                duration = peer.Seconds + (peer.Finished ? 0 : _elapsed - peer.ReceivedAt);
            }
            if (!publish && !peer.Reply) continue;
            var echo = peer.Confirmed || peer.Reply ? peer.Round : 0;
            peer.Reply = false;
            send(new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.EncounterDps, TargetId = player, Scene = scene, ObjectPath = Id,
                Key = round, Sequence = echo, Part = (ushort) (_ended ? 1 : 0),
                PlayTime = (float) _elapsed, Amounts = [_damage]
            });
        }

        if (_rows.Count > 0 && _sinceRefresh < .2d && !publish) return;
        _sinceRefresh = 0;
        _rows.Clear();
        double Average(int total) => duration > 0 ? total / duration : 0;
        _rows.Add((name, Average(_damage), true));
        foreach (var peer in _peers.Values) {
            _rows.Add((peer.Name, Average(peer.Damage), false));
        }
    }
}
