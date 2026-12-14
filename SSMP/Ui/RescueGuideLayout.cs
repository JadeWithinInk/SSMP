using System;
using System.Collections.Generic;
using System.Numerics;

namespace SSMP.Ui;

internal sealed class RescueGuideLayout {
    internal const float LabelWidth = 238f;
    private static readonly Vector2 LabelHalf = new(LabelWidth * .5f, NeedleLayout.LabelHeight * .5f);
    private readonly List<(Vector2 Low, Vector2 High)> _occupied = [];

    internal void Clear() => _occupied.Clear();

    internal bool TryPlace(Vector2 frame, Vector2 target, bool outside, out Vector2 label, out Vector2 needle) {
        label = needle = default;
        var limit = frame * .5f - new Vector2(NeedleLayout.Margin);
        if (!(limit.X >= LabelHalf.X && limit.Y >= LabelHalf.Y) ||
            !float.IsFinite(target.X) || !float.IsFinite(target.Y)) return false;
        var axis = Vector2.Zero;
        if (outside) {
            if (!NeedleLayout.TryPlace(target, frame, LabelWidth, out needle, out label)) return false;
            axis = Vector2.Abs(Vector2.Normalize(target));
        } else {
            label = Vector2.Clamp(target + new Vector2(0, LabelHalf.Y + 8f), LabelHalf - limit, limit - LabelHalf);
        }

        var low = label - LabelHalf;
        var high = label + LabelHalf;
        if (outside) {
            var extent = (axis * NeedleLayout.NeedleWidth +
                          new Vector2(axis.Y, axis.X) * NeedleLayout.NeedleHeight) * .5f;
            low = Vector2.Min(low, needle - extent);
            high = Vector2.Max(high, needle + extent);
        }

        var vertical = axis.X >= axis.Y;
        for (var pass = 0; pass < 2; pass++, vertical = !vertical) {
            for (var i = 0; i <= _occupied.Count * 2 + 2; i++) {
                var distance = (i + 1) / 2 * (i % 2 == 0 ? -1 : 1);
                var offset = vertical ? new Vector2(0f, distance * (high.Y - low.Y + 5f))
                    : new Vector2(distance * (high.X - low.X + 5f), 0f);
                if (!Reserve(low + offset, high + offset, limit)) continue;
                label += offset;
                needle += offset;
                return true;
            }
        }
        return false;
    }

    private bool Reserve(Vector2 low, Vector2 high, Vector2 limit) {
        if (low.X < -limit.X - .01f || low.Y < -limit.Y - .01f ||
            high.X > limit.X + .01f || high.Y > limit.Y + .01f) return false;
        foreach (var area in _occupied) {
            if (low.X < area.High.X && high.X > area.Low.X && low.Y < area.High.Y && high.Y > area.Low.Y) {
                return false;
            }
        }
        _occupied.Add((low, high));
        return true;
    }
}
