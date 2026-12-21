using System.Collections.Generic;
using System.Numerics;

namespace SSMP.Game.Client.Save;

internal sealed class RescueWatch {
    private bool _jumpReleased;
    private Vector3? _vignetteHome;
    internal ushort? Target { get; private set; }

    internal Vector3 FollowVignette(Vector3 current, Vector2 offset) {
        _vignetteHome ??= current;
        return _vignetteHome.Value + new Vector3(offset, 0);
    }

    internal Vector3? ReleaseVignette() {
        var home = _vignetteHome;
        _vignetteHome = null;
        return home;
    }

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
