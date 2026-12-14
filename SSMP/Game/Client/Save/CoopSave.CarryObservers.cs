using System.Collections.Generic;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly Dictionary<(ushort Carrier, ushort Rider, int Pair), CarryView> _observedCarries = [];
    private readonly List<(ushort Carrier, ushort Rider, int Pair)> _endedCarries = [];

    private void ClearObservedCarries() {
        foreach (var view in _observedCarries.Values) view.Clear();
        _observedCarries.Clear();
        _endedCarries.Clear();
    }

    private ObservedCarry CarryAt(ushort id, float now) =>
        _vitals.TryGetValue(id, out var sample) && _playerData.TryGetValue(id, out var member)
            ? sample.ViewOfCarry(member.LastRoomOrder, now) : default;

    private void DrawObservedCarries(bool enabled, float now) {
        _endedCarries.Clear();
        foreach (var (key, view) in _observedCarries) {
            var carrier = CarryAt(key.Carrier, now);
            if (enabled && ActionPeer(key.Carrier, out _) && ActionPeer(key.Rider, out _)) {
                var rider = CarryAt(key.Rider, now);
                if (carrier.Partner == key.Rider && carrier.PairId == key.Pair &&
                    carrier.Role is CarryMode.ThrowLeft or CarryMode.ThrowRight && !view.Tossing)
                    view.Launch(carrier.Role == CarryMode.ThrowRight ? 1 : -1);
                if (view.Tossing) {
                    if (view.Finish()) continue;
                    view.Clear();
                    _endedCarries.Add(key);
                    continue;
                }
                if (carrier.Partner == key.Rider && carrier.PairId == key.Pair &&
                    carrier.With(key.Carrier, rider)) continue;
                if ((carrier == default || carrier == new ObservedCarry(CarryMode.Carrying, key.Rider, key.Pair)) &&
                    (rider == default || rider == new ObservedCarry(CarryMode.Riding, key.Carrier, key.Pair)) &&
                    (Released(key.Carrier) || Released(key.Rider))) {
                    view.Lower();
                    if (view.Finish()) continue;
                }
            }
            view.Clear();
            _endedCarries.Add(key);
        }
        foreach (var key in _endedCarries) _observedCarries.Remove(key);
        if (!enabled || _checkedMembers.Count < 2) return;
        foreach (var id in _checkedMembers) {
            var carrier = CarryAt(id, now);
            if (carrier.Role != CarryMode.Carrying || !carrier.With(id, CarryAt(carrier.Partner, now)) ||
                !ActionPeer(id, out var adult) || !ActionPeer(carrier.Partner, out var child)) continue;
            var key = (id, carrier.Partner, carrier.PairId);
            if (!_observedCarries.TryGetValue(key, out var view)) _observedCarries[key] = view = new CarryView();
            view.Show(adult, child);
        }

        bool Released(ushort id) => _vitals.TryGetValue(id, out var sample) && sample.CarryView == default &&
            sample.ReleasedCarry(_playerData[id].LastRoomOrder, now);
    }
}
