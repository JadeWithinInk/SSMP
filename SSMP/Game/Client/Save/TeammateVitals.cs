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
    private string? _lastNeedle;
    internal ObservedTether Observed { get; set; }

    internal ObservedTether ViewOfPair(long order, float now) =>
        now - _received is >= 0f and < TetherSession.Lease && Read(order, now) is { Health: > 0 }
            ? Observed : default;

    internal ObservedCarry CarryView { get; set; }

    internal ObservedCarry ViewOfCarry(long order, float now) =>
        now - _received is >= 0f and < CarrySession.Lease && Read(order, now) is { Health: > 0 }
            ? CarryView : default;

    internal SilkSignal Silk { get; set; }
    internal SeenSilk Seen { get; set; }
    private string? _lastSilkOffer;

    internal bool BusyWithOther => Seen != default || Observed != default || CarryView != default ||
        _tether != default || _carry != default;

    internal bool HandledSilkOffer => Silk.IsOffer && _lastSilkOffer == Silk.Token;

    internal bool TakeSilkOffer(long order, float now) {
        if (!Silk.IsOffer || HandledSilkOffer || !RecentSilk(order, now)) return false;
        _lastSilkOffer = Silk.Token;
        return true;
    }

    internal float SilkAge(long order, float now) =>
        order == _roomOrder && _value is { Health: > 0 } ? now - _received : float.PositiveInfinity;

    internal bool RecentSilk(long order, float now) => SilkAge(order, now) is >= 0f and < CrossSilk.Lease;

    private CarrySignal _carry;
    private bool _grabbable;
    private string? _lastGrab;

    internal bool NewGrab(CarrySignal signal) {
        if (signal.Mode != CarryMode.Grab || signal.Offer == _lastGrab) return false;
        _lastGrab = signal.Offer;
        return true;
    }

    internal bool CanBeGrabbed(long roomOrder, float now) =>
        _grabbable && now - _received < Heartbeat + .4f && Read(roomOrder, now) is { Health: > 0 };

    internal bool ReleasedCarry(long roomOrder, float now) =>
        _carry == default && !_bracing && _tether == default && now - _received is >= 0f and < CarrySession.Lease &&
        Read(roomOrder, now) is { Health: > 0 };

    internal CarrySignal Carry(long roomOrder, float now) =>
        now - _received is >= 0f and < CarrySession.Lease && Read(roomOrder, now) is { Health: > 0 }
            ? _carry : default;

    internal TetherSignal Tether(long roomOrder, float now) =>
        now - _received is >= 0f and < TetherSession.Lease && Read(roomOrder, now) is { Health: > 0 }
            ? _tether : default;

    internal TetherSignal TetherAtStep(long roomOrder, float now, float physicsStep) {
        if (_tether.Mode == TetherMode.Anchor && now < _received && physicsStep > 0f &&
            _received - now <= System.Math.Min(physicsStep, .04f)) now = _received;
        return Tether(roomOrder, now);
    }

    internal bool TakeNeedle(long roomOrder, float now) {
        if (_tether.Mode != TetherMode.Offer || _lastNeedle == _tether.Offer) return false;
        _lastNeedle = _tether.Offer;
        return Tether(roomOrder, now).Mode == TetherMode.Offer;
    }

    internal string BraceToken { get; set; } = "";
    internal bool AirBrace { get; set; }
    internal string AidToken { get; private set; } = "";
    internal float Issued { get; private set; }
    internal float EstimatedTime(float now) => Issued + (now - _received);

    internal bool Bracing(long roomOrder, float now) =>
        _bracing && BraceToken.Length == 32 && now >= _received && now - _received < (AirBrace ? .29f : .7f) &&
        Read(roomOrder, now) is { Health: > 0 };

    internal float AlertUntil { get; private set; }

    internal bool Receive(ulong currentCheck, string currentRoom, long roomOrder, ulong check, string room,
        ulong sequence, IReadOnlyList<int> data, float now, bool bracing = false, string aidToken = "", float issued = 0f,
        TetherSignal tether = default, CarrySignal carry = default, bool grabbable = false) {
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
        CarryView = default;
        Silk = default;
        Seen = default;
        BraceToken = "";
        AirBrace = false;
        _tether = bracing ? default : tether;
        _carry = bracing || tether != default ? default : carry;
        _grabbable = grabbable && !bracing && tether == default && carry == default;
        AidToken = aidToken;
        Issued = issued;
        return true;
    }

    internal TeammateVitals? Read(long roomOrder, float now) =>
        _roomOrder == roomOrder && now - _received < Timeout ? _value : null;

    internal void Invalidate() {
        BraceToken = "";
        AirBrace = false;
        _value = null;
        AlertUntil = 0f;
    }
}
