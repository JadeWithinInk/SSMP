using System;
using System.Collections.Generic;
using System.Linq;

namespace SSMP.Game.Client.Save;

internal sealed class BossWishDrops {
    private readonly Dictionary<string, CoopHostSyncItem> _drops;
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _settled = new(StringComparer.Ordinal);
    private int? _version;

    internal BossWishDrops(CoopHostSyncData rules) {
        _drops = rules.Items.Where(pair => pair.Value.OnceFor is { Count: > 0 })
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }

    internal static bool CanShare(string name, CoopHostSyncItem item, Func<string, bool> completed, bool eggGiven) =>
        !(eggGiven && name == "Pickled Roach Egg") && item.OnceFor != null && item.OnceFor.Any(quest => !completed(quest));

    internal bool NeedsUpdate(int version) => _version != version || _pending.Count > 0;

    internal void Receive(ulong check, ulong key, IEnumerable<string> names) {
        if (check == 0 || check != key) return;
        foreach (var name in names) {
            if (_drops.ContainsKey(name) && !_settled.Contains(name)) _pending.Add(name);
        }
    }

    internal void Taken(string name) {
        if (!_drops.ContainsKey(name)) return;
        _settled.Add(name);
        _pending.Remove(name);
    }

    internal bool IsDrop(string name) => _drops.ContainsKey(name);

    internal bool CanCollect(string name, int amount, int hidden, Func<string, bool> completed, bool eggGiven) =>
        amount == 0 && hidden == 0 && !_settled.Contains(name) && CanShare(name, _drops[name], completed, eggGiven);

    internal List<string>? Reconcile(
        int version, Func<string, bool> held, Func<string, bool> completed, bool eggGiven, Func<string, bool> give
    ) {
        List<string>? send = null;
        foreach (var (name, item) in _drops) {
            if (_settled.Contains(name) || !CanShare(name, item, completed, eggGiven)) continue;

            if (held(name)) {
                (send ??= []).Add(name);
                _settled.Add(name);
            } else if (_pending.Contains(name) && give(name)) {
                _settled.Add(name);
            }
        }
        _pending.Clear();
        _version = version;
        return send;
    }
}
