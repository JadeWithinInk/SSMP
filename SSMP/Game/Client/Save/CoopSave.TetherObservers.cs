using System.Collections.Generic;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly Dictionary<(ushort Upper, ushort Lower, int Pair), TetherView> _observedTethers = [];
    private readonly List<(ushort Upper, ushort Lower, int Pair)> _finishedTethers = [];

    private void ClearObservedTethers() {
        foreach (var view in _observedTethers.Values) view.Clear();
        _observedTethers.Clear();
        _finishedTethers.Clear();
    }

    private ObservedTether ObservedAt(ushort id) =>
        _vitals.TryGetValue(id, out var sample) && _playerData.TryGetValue(id, out var member)
            ? sample.ViewOfPair(member.LastRoomOrder, Time.unscaledTime) : default;

    private void DrawObservedTethers(HeroController hero, bool enabled) {
        if (!enabled || _checkedMembers.Count < 2) {
            if (_observedTethers.Count > 0) ClearObservedTethers();
            return;
        }

        foreach (var id in _checkedMembers) {
            var upper = ObservedAt(id);
            if (upper.Mode != TetherMode.Anchor || !upper.With(id, ObservedAt(upper.Partner))) continue;
            var key = (id, upper.Partner, upper.PairId);
            if (!_observedTethers.ContainsKey(key)) _observedTethers.Add(key, new TetherView(ShowRescueBurst));
        }

        _finishedTethers.Clear();
        foreach (var (key, view) in _observedTethers) {
            var upper = ObservedAt(key.Upper);
            var lower = ObservedAt(key.Lower);
            if (CarryAt(key.Lower, Time.unscaledTime) == default && CarryAt(key.Upper, Time.unscaledTime) == default &&
                ActionPeer(key.Upper, out var standing) && ActionPeer(key.Lower, out var moving)) {
                if (upper.Partner == key.Lower && upper.PairId == key.Pair && upper.With(key.Upper, lower)) {
                    view.Show(hero, standing, moving, "", lower.Mode);
                    continue;
                }
                if (view.Pulling && lower == default && (moving.transform.position - standing.transform.position).sqrMagnitude < 9f)
                    view.Land();
                if (view.Recovering && lower == default && (upper == default || upper.PairId == key.Pair)) {
                    view.Recover(hero);
                    continue;
                }
            }
            view.Clear();
            _finishedTethers.Add(key);
        }
        foreach (var key in _finishedTethers) _observedTethers.Remove(key);
    }
}
