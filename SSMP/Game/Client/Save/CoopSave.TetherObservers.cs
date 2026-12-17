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
            if (!_observedTethers.ContainsKey(key)) _observedTethers.Add(key, new TetherView());
        }

        _finishedTethers.Clear();
        var grab = ActionSettings().CoopHandhold;
        foreach (var (key, view) in _observedTethers) {
            var upper = ObservedAt(key.Upper);
            var lower = ObservedAt(key.Lower);
            var carrier = CarryAt(key.Upper, Time.unscaledTime);
            var rider = CarryAt(key.Lower, Time.unscaledTime);
            if (ActionPeer(key.Upper, out var standing) && ActionPeer(key.Lower, out var moving)) {
                if (carrier == default && rider == default) {
                    if (upper.Partner == key.Lower && upper.PairId == key.Pair && upper.With(key.Upper, lower)) {
                        view.Show(hero, standing, moving, "", lower.Mode, grab: grab);
                        continue;
                    }
                    if (view.Pulling && lower == default &&
                        (moving.transform.position - standing.transform.position).sqrMagnitude < 9f) view.Land();
                    if (view.Recovering && lower == default && (upper == default || upper.PairId == key.Pair)) {
                        view.Recover(hero);
                        continue;
                    }
                } else if (grab && view.Pulling) {
                    var caught = carrier == new ObservedCarry(CarryMode.Carrying, key.Lower, key.Pair);
                    var riding = rider == new ObservedCarry(CarryMode.Riding, key.Upper, key.Pair);
                    if (caught && riding) {
                        view.Clear();
                        _finishedTethers.Add(key);
                        if (!_observedCarries.ContainsKey(key)) {
                            var carry = new CarryView();
                            _observedCarries.Add(key, carry);
                            carry.CatchFromTether(standing, moving);
                        }
                        continue;
                    }
                    if (caught && lower == new ObservedTether(TetherMode.Pull, key.Upper, key.Pair) ||
                        riding && upper == new ObservedTether(TetherMode.Anchor, key.Lower, key.Pair)) {
                        view.Show(hero, standing, moving, "", TetherMode.Pull, grab: true);
                        continue;
                    }
                }
            }
            view.Clear();
            _finishedTethers.Add(key);
        }
        foreach (var key in _finishedTethers) _observedTethers.Remove(key);
    }
}
