using System;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal sealed class CocoonCrawl {
    internal const ushort Step = 1;
    internal const ushort Shake = 2;
    internal const ushort Hop = 3;
    private const float Reach = 5f;
    private const float Stride = .125f;
    private float _nextStep;
    private float _started;
    private ushort _motion;

    private (float X, float Y, float Angle) _rest;

    private bool _anchored;
    private float _spawnOffset;

    internal void Spawn() {
        _spawnOffset = Offset;
        _anchored = false;
    }

    internal void Anchor(float x, float y, float angle) {
        if (_anchored) return;
        _rest = (x - _spawnOffset, y, angle);
        _anchored = true;
    }

    internal (float X, float Y, float Angle) At(float angle, float height) =>
        (_rest.X + Offset, _rest.Y + height, _rest.Angle + angle);

    internal ulong Sequence { get; private set; }
    internal float Offset { get; private set; }

    internal CoopSaveUpdate Snapshot(ulong key, string scene) => new() {
        Kind = CoopSaveUpdateKind.RescueOffer, Key = key, Scene = scene,
        Sequence = Sequence, Part = _motion, Values = [Offset]
    };

    internal bool Receive(CoopSaveUpdate update, ulong key, string scene, float now) =>
        update.Kind == CoopSaveUpdateKind.RescueOffer && update.Key == key && scene.Length != 0 &&
        update.Scene == scene && update.Values.Count == 1 &&
        Accept(update.Sequence, update.Values[0], update.Part, now);

    internal float Next(int direction, float now) {
        if (direction == 0 || now < _nextStep) return Offset;
        _nextStep = now + .09f;
        return System.Math.Clamp(Offset + System.Math.Sign(direction) * Stride, -Reach, Reach);
    }

    internal bool Accept(ulong sequence, float offset, ushort motion, float now) {
        if (sequence <= Sequence || !(MathF.Abs(offset) <= Reach) || motion is < Step or > Hop) return false;
        Sequence = sequence;
        Offset = offset;
        _started = now;
        _motion = motion;
        _nextStep = now + Duration(motion);
        return true;
    }

    internal bool CanGesture(float now) => _motion == Step || now >= _nextStep;

    internal bool Pose(float now, bool enabled, out float angle, out float height) {
        angle = height = 0f;
        if (_motion == 0) return false;
        var t = (now - _started) / Duration(_motion);
        if (!enabled || t >= 1f) {
            _motion = 0;
        } else if (_motion == Shake) {
            angle = 15f * MathF.Sin(t * 6f * MathF.PI) * (1f - t);
        } else if (_motion == Hop) {
            height = .2f * 4f * t * (1f - t);
        } else {
            angle = 7f * MathF.Sin((Offset / Stride + t) * MathF.PI);
        }
        return true;
    }

    private static float Duration(ushort motion) => motion == Step ? .09f : .32f;
}
