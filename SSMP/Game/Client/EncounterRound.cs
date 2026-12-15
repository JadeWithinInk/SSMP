using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client;

internal sealed class EncounterRound(string scene, string id, ulong round, string name, string key) {
    private sealed class Peer(string name, string key) {
        internal readonly string Name = name;
        internal readonly string Key = key;
        internal ulong Round;
        internal readonly EncounterStats Stats = new();
        internal float Seconds;
        internal double ReceivedAt;
        internal bool Confirmed;
        internal ushort Outcome;
        internal bool Left;
        internal ulong Helping, Assisted;
        internal bool Reply;
        internal bool Finished => Outcome != 0;
    }

    internal const string Title = "Title";
    private readonly Dictionary<ushort, Peer> _peers = new();
    private readonly List<(string Name, double Dps, bool Local)> _rows = [];
    private readonly EncounterStats _local = new();
    private double _elapsed;
    private double _sinceFinish;
    private double _sinceSend = 1;
    private double _sinceRefresh;
    private int _streak;
    private bool _dirty = true;
    private ushort _outcome;
    private EncounterReport? _report;

    internal string Id { get; private set; } = id;
    internal bool Running => _outcome == 0;
    internal bool Arena => Id.StartsWith("BattleScene:", StringComparison.Ordinal);
    internal float Opacity => (float) System.Math.Min(1d, System.Math.Max(0d, (8.5d - _sinceFinish) * 2d));
    internal IReadOnlyList<(string Name, double Dps, bool Local)> Rows => _rows;
    internal EncounterReport? Report => Running ? null : _report ??= Snapshot();
    internal EncounterShortcut Shortcut { get; } = new();
    internal int Wave { get; private set; }
    internal string? Cheered { get; private set; }

    internal bool TryCheer(EncounterReportRow row) {
        if (Cheered != null || row.Local || !row.Complete || Report is not { } report) return false;
        foreach (var member in report.Rows) {
            if (member != row) continue;
            Cheered = row.Name;
            return true;
        }
        return false;
    }

    internal void RecordWave(string path, int index) {
        if (Running && Arena && Id == path && index >= Wave && index < int.MaxValue) Wave = index + 1;
    }

    internal static bool CanEnterArena(bool started, bool lockedIn, int wave, bool ending) =>
        started && lockedIn && wave >= 0 && !ending;

    internal void StartTracking(bool fromStart, bool reliable) {
        _local.FromStart = fromStart;
        _local.Reliable = reliable;
    }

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
        _local.Damage += System.Math.Min(amount, int.MaxValue - _local.Damage);
        _dirty = true;
    }

    internal void Hit() {
        if (!Running || _local.Down) return;
        _local.Hits++;
        _streak = 0;
        _dirty = true;
    }

    internal void Parry() {
        if (!Running || _local.Down) return;
        _local.Parries++;
        _local.BestStreak = System.Math.Max(_local.BestStreak, ++_streak);
        _dirty = true;
    }

    internal void Down() {
        if (!Running || _local.Down) return;
        _local.Down = true;
        _local.Downs++;
        _streak = 0;
        _dirty = true;
    }

    internal void Revived() {
        if (!Running || !_local.Down) return;
        _local.Down = false;
        _dirty = true;
    }

    internal void Help(ushort id, ulong cocoon) {
        if (Running && _peers.TryGetValue(id, out var peer) && !peer.Left && cocoon > peer.Assisted) {
            peer.Helping = cocoon;
        }
    }

    internal void ConfirmRescue(ushort id, ulong cocoon) {
        if (!Running || cocoon == 0 || !_peers.TryGetValue(id, out var peer) || peer.Left || peer.Helping != cocoon) return;
        peer.Assisted = cocoon;
        peer.Helping = 0;
        _local.Rescues++;
        _dirty = true;
    }

    internal void FinalBlow(bool oneMask) {
        if (!Running || _local.Damage <= 0) return;
        _local.Finisher = true;
        _local.OneMask = oneMask;
    }

    internal void Finish(bool victory = true) {
        if (!Running) return;
        _outcome = victory ? (ushort) 1 : (ushort) 2;
        _dirty = true;
    }

    internal void Receive(CoopSaveUpdate update) {
        if (update.Kind != CoopSaveUpdateKind.EncounterDps || update.Scene != scene ||
            (update.ObjectPath != Id && Id != Title && update.ObjectPath != Title) ||
            !_peers.TryGetValue(update.PlayerId, out var peer) || peer.Left || update.Key == 0 ||
            update.Part > 2 || !EncounterStats.Valid(update.Amounts) ||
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
            !peer.Stats.Accept(update.Amounts)) return;

        peer.Reply |= !peer.Confirmed || !Running && update.Part != 0;
        peer.Round = update.Key;
        if (!peer.Confirmed || update.PlayTime > peer.Seconds) peer.ReceivedAt = _elapsed;
        peer.Seconds = update.PlayTime;
        peer.Confirmed = true;
        peer.Outcome = update.Part;
        _report = null;
        _sinceRefresh = .2d;
    }

    private double Duration() {
        var leader = key;
        var duration = _elapsed;
        foreach (var peer in _peers.Values) {
            if ((!peer.Left || peer.Finished) && peer.Confirmed && peer.Key.Length > 0 &&
                string.CompareOrdinal(peer.Key, leader) < 0 && (Running || peer.Finished)) {
                leader = peer.Key;
                duration = peer.Seconds + (peer.Finished ? 0 : _elapsed - peer.ReceivedAt);
            }
        }

        return duration;
    }

    private EncounterReport Snapshot() {
        List<(string, EncounterStats, bool, double)> players = [(name, _local, _local.Reliable, _elapsed)];
        foreach (var peer in _peers.Values) {
            players.Add((peer.Name, peer.Stats, peer.Outcome == _outcome && peer.Stats.Reliable, peer.Seconds));
        }

        return new EncounterReport(scene, Id, Arena, _outcome == 1, Duration(), players, Wave);
    }

    internal void Tick(float seconds, Action<CoopSaveUpdate> send, bool finish = false) {
        if (Running) _elapsed += seconds;
        else _sinceFinish += seconds;
        if (finish) Finish();

        _sinceSend += seconds;
        _sinceRefresh += seconds;
        var publish = _dirty && (!Running || _sinceSend >= .5d) || Running && _sinceSend >= 1d ||
                      !Running && _sinceFinish <= 2d && _sinceSend >= .5d;
        if (publish) {
            _dirty = false;
            _sinceSend = 0;
        }

        foreach (var (player, peer) in _peers) {
            if (peer.Left || !publish && !peer.Reply) continue;
            var echo = peer.Confirmed || peer.Reply ? peer.Round : 0;
            peer.Reply = false;
            send(new CoopSaveUpdate {
                Kind = CoopSaveUpdateKind.EncounterDps, TargetId = player, Scene = scene, ObjectPath = Id,
                Key = round, Sequence = echo, Part = _outcome,
                PlayTime = (float) _elapsed, Amounts = _local.Pack()
            });
        }

        if (_rows.Count > 0 && _sinceRefresh < .2d && !publish) return;
        _sinceRefresh = 0;
        _rows.Clear();
        var duration = Duration();
        double Average(int total) => duration > 0 ? total / duration : 0;
        _rows.Add((name, Average(_local.Damage), true));
        foreach (var peer in _peers.Values) {
            _rows.Add((peer.Name, Average(peer.Stats.Damage), false));
        }
    }
}
