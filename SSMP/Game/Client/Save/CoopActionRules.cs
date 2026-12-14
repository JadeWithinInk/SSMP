using System;

namespace SSMP.Game.Client.Save;

internal struct CoopTarget {
    internal const float Reach = 5f;
    private ushort? _player;
    private float _distance;
    private bool _ahead;
    private bool _tied;

    internal readonly bool HasCandidate => _player.HasValue;
    internal readonly ushort? Id => _tied ? null : _player;

    internal void Consider(ushort id, float x, float y, bool right, float reach = Reach) {
        var distance = x * x + y * y;
        if (!(distance <= reach * reach)) return;
        var ahead = MathF.Abs(x) < .15f || (x > 0) == right;
        if (_player.HasValue) {
            if (ahead == _ahead) {
                if (MathF.Abs(distance - _distance) < .05f) {
                    _tied = true;
                    _distance = MathF.Min(distance, _distance);
                    return;
                }
                if (distance > _distance) return;
            } else if (!ahead) return;
        }
        _player = id;
        _distance = distance;
        _ahead = ahead;
        _tied = false;
    }
}

internal struct DuetLink {
    internal const float Range = 5f;
    internal int? Nearest { get; private set; }
    private float _distance;

    internal void Consider(int player, float squaredDistance) {
        if (squaredDistance <= Range * Range && (Nearest == null || squaredDistance < _distance)) {
            Nearest = player;
            _distance = squaredDistance;
        }
    }
}

internal enum AidMessage : ushort {
    Request,
    Applied,
    Declined
}

internal sealed class AidPayment {
    internal bool Cancelled { get; private set; }
    internal int Paid { get; private set; }

    internal void Record(int before, int after) => Paid = System.Math.Max(0, before - after);

    internal int Cancel() {
        Cancelled = true;
        var amount = Paid;
        Paid = 0;
        return amount;
    }

    internal static bool EndsCast(string state, bool starting) => state switch {
        "Cancel All" => !starting,
        "Cancel Frame" or "End Bind" or "Idle" => true,
        _ => false
    };
}

internal sealed class AidReceipt {
    private ulong _last;
    private AidMessage _result;

    internal AidMessage Answer(ulong number, Func<bool> apply) {
        if (number < _last || number == 0) return AidMessage.Declined;
        if (number == _last) return _result;
        _last = number;
        _result = AidMessage.Declined;
        if (apply()) _result = AidMessage.Applied;
        return _result;
    }

    internal static int Recovery(int health, int maximum) =>
        health > 0 && health < maximum ? System.Math.Min(2, maximum - health) : 0;

    internal static bool Fresh(string current, string requested, float issued, float now) =>
        current.Length != 0 && current == requested && now - issued is >= 0f and <= 3f;
}
