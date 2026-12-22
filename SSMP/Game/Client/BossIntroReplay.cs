using System;
using System.Collections.Generic;
using System.Linq;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client;

internal sealed class BossIntroReplay {
    private readonly Dictionary<(ushort, string, string), BossRoomUpdate> _waiting = new();
    private float _retryAt;

    internal bool HasPending => _waiting.Count != 0;

    internal static bool CanDeliver(bool active, bool switching) => active && !switching;

    internal static bool RememberMissed(string eventName, List<string>? taken, HashSet<string> missed) {
        if (taken?.Contains(eventName) == true) {
            return false;
        }
        missed.Add(eventName);
        return true;
    }

    internal static bool RememberTaken(string eventName, List<string> taken, HashSet<string>? missed,
        bool active = true, bool switching = false) {
        if (!CanDeliver(active, switching)) return false;
        missed?.Remove(eventName);
        if (taken.Contains(eventName)) {
            return false;
        }
        taken.Add(eventName);
        return true;
    }

    internal void Receive(BossRoomUpdate update, uint visit, Func<BossRoomUpdate, bool> apply) {
        if (update.Visit != visit) {
            return;
        }
        var key = (update.PlayerId, update.Path, update.FsmName);
        if (apply(update)) {
            _waiting.Remove(key);
        } else {
            // Each controller sends its cumulative opening. Keep the newest until its FSM can take it.
            _waiting[key] = update;
        }
    }

    internal void Retry(uint visit, float now, Func<BossRoomUpdate, bool> apply) {
        if (_waiting.Count == 0 || now < _retryAt) {
            return;
        }
        _retryAt = now + 0.5f;
        foreach (var pair in _waiting.ToArray()) {
            if (pair.Value.Visit != visit || apply(pair.Value)) {
                _waiting.Remove(pair.Key);
            }
        }
    }

    internal void Clear() {
        _waiting.Clear();
        _retryAt = 0;
    }
}
