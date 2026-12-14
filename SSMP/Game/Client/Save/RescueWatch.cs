using System.Collections.Generic;

namespace SSMP.Game.Client.Save;

internal sealed class RescueWatch {
    private bool _jumpReleased;
    internal ushort? Target { get; private set; }

    internal void Reset() {
        _jumpReleased = false;
        Target = null;
    }

    internal void Update(List<ushort> available, bool inputEnabled, bool jumpHeld, int step) {
        if (available.Count == 0) {
            Reset();
            return;
        }

        var toggle = inputEnabled && jumpHeld && _jumpReleased;
        _jumpReleased = inputEnabled && !jumpHeld;
        if (toggle) {
            Target = Target.HasValue ? null : available[0];
            return;
        }

        if (Target is not { } id) return;
        var index = available.BinarySearch(id);
        if (index < 0) {
            Target = available[~index % available.Count];
        } else if (inputEnabled && step != 0) {
            Target = available[(index + step + available.Count) % available.Count];
        }
    }
}
