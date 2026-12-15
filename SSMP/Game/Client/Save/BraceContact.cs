using System.Collections.Generic;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal sealed class BraceContact {
    private readonly List<Collider2D> _overlap = [];
    private readonly List<RaycastHit2D> _sweep = [];
    private Dictionary<(ushort, int), BraceTrack> _current = new(), _previous = new();

    internal void NextFrame() {
        (_current, _previous) = (_previous, _current);
        _current.Clear();
    }

    internal void Clear() {
        _overlap.Clear();
        _sweep.Clear();
        _current.Clear();
        _previous.Clear();
    }

    internal bool Touches(PhysicsScene2D scene, ushort id, string token, GameObject strike,
        Vector2 origin, Vector2 point, Vector2 size, float now) {
        var delta = point - origin;
        var track = new BraceTrack(strike.GetInstanceID(), token, delta.x, delta.y, now);
        var key = (id, track.Strike);
        _current[key] = track;
        var filter = new ContactFilter2D().NoFilter();
        scene.OverlapBox(point, size, 0f, filter, _overlap);
        foreach (var collider in _overlap) {
            if (collider.gameObject == strike) return true;
        }
        if (!_previous.TryGetValue(key, out var previous) || !previous.SweepTo(track, out var x, out var y)) return false;
        var shift = new Vector2(x, y);
        scene.BoxCast(point + shift, size, 0f, -shift.normalized, shift.magnitude, filter, _sweep);
        foreach (var hit in _sweep) {
            if (hit.collider.gameObject == strike) return true;
        }
        return false;
    }
}
