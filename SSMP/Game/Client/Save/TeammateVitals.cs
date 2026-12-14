using System.Collections.Generic;

namespace SSMP.Game.Client.Save;

internal enum VitalsMode {
    Always,
    Combat,
    Low,
    Off
}

internal readonly record struct TeammateVitals(int Health, int MaxHealth, int Blue, int Silk, int MaxSilk) {
    internal bool Low => Health + Blue <= 2;

    internal bool Valid => MaxHealth is > 0 and <= 64 && Health >= 0 && Health <= MaxHealth &&
                           Blue is >= 0 and <= 64 && MaxSilk is >= 0 and <= 128 && Silk >= 0 && Silk <= MaxSilk;

    internal static bool Show(VitalsMode mode, bool combat, bool rescue, TeammateVitals? reading) => mode switch {
        VitalsMode.Off => false,
        VitalsMode.Always => true,
        VitalsMode.Low => rescue || reading is { Low: true },
        _ => combat || rescue
    };

    internal List<int> Pack() => [Health, MaxHealth, Blue, Silk, MaxSilk];
}

internal sealed class VitalsSample {
    internal const float Heartbeat = 1f;
    private const float Timeout = 3f;
    private ulong _sequence;
    private long _roomOrder;
    private float _received;
    private TeammateVitals? _value;
    private bool _bracing;
    private TetherSignal _tether;
    internal ObservedTether Observed { get; set; }

    internal ObservedTether ViewOfPair(long order, float now) =>
        now - _received is >= 0f and < TetherSession.Lease && Read(order, now) is { Health: > 0 }
            ? Observed : default;
    private HandholdSignal _handhold;
    private bool _canInvite;

    internal bool CanInvite(long roomOrder, float now) =>
        _canInvite && now - _received < Heartbeat + .4f && Read(roomOrder, now) is { Health: > 0 };

    internal HandholdSignal Handhold(long roomOrder, float now) =>
        now - _received is >= 0f and < HandholdSession.Lease && Read(roomOrder, now) is { Health: > 0 }
            ? _handhold : default;

    internal TetherSignal Tether(long roomOrder, float now) =>
        now - _received is >= 0f and < TetherSession.Lease && Read(roomOrder, now) is { Health: > 0 }
            ? _tether : default;

    internal string BraceToken { get; set; } = "";
    internal string AidToken { get; private set; } = "";
    internal float Issued { get; private set; }
    internal float EstimatedTime(float now) => Issued + (now - _received);

    internal bool Bracing(long roomOrder, float now) =>
        _bracing && now - _received < .7f && Read(roomOrder, now) is { Health: > 0 };

    internal float AlertUntil { get; private set; }

    internal bool Receive(ulong currentCheck, string currentRoom, long roomOrder, ulong check, string room,
        ulong sequence, IReadOnlyList<int> data, float now, bool bracing = false, string aidToken = "", float issued = 0f,
        TetherSignal tether = default, HandholdSignal handhold = default, bool canInvite = false) {
        if (check == 0 || check != currentCheck || string.IsNullOrEmpty(room) || room != currentRoom ||
            sequence <= _sequence || data.Count != 5) return false;
        var value = new TeammateVitals(data[0], data[1], data[2], data[3], data[4]);
        if (!value.Valid) return false;
        if (!value.Low) AlertUntil = 0f;
        else if (Read(roomOrder, now) is not { Low: true }) AlertUntil = now + .8f;
        _sequence = sequence;
        _roomOrder = roomOrder;
        _received = now;
        _value = value;
        _bracing = bracing;
        Observed = default;
        BraceToken = "";
        _tether = bracing ? default : tether;
        _handhold = bracing || tether != default ? default : handhold;
        _canInvite = canInvite && !bracing && tether == default && handhold == default;
        AidToken = aidToken;
        Issued = issued;
        return true;
    }

    internal TeammateVitals? Read(long roomOrder, float now) =>
        _roomOrder == roomOrder && now - _received < Timeout ? _value : null;

    internal void Invalidate() {
        BraceToken = "";
        _value = null;
        AlertUntil = 0f;
    }
}
