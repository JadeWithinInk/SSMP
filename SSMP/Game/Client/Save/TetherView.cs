using System;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal sealed class TetherView {
    private readonly TetherThread _thread = new();
    private GameObject? _upper, _lower;
    private CoopPose? _upperPose, _lowerPose;
    private string? _offer;
    private float _offeredAt;
    private bool _confirmed;
    private float _pullAt = -1f;
    private float _releasedAt = -1f;
    private int _direction;
    private bool _failed;
    private float _tilt, _arrival;
    private float _scale = 1f;
    private Vector2 _lastLower;

    internal bool Pulling => _pullAt >= 0f && _releasedAt < 0f;
    internal bool Recovering => _releasedAt >= 0f;

    internal void Show(HeroController hero, GameObject upper, GameObject lower, string token, TetherMode mode,
        Vector2 heading = default, float remaining = -1f, bool grab = false) {
        if (upper != _upper || lower != _lower || token != _offer || Recovering) {
            Clear();
            _upper = upper;
            _lower = lower;
            _offer = token;
            _offeredAt = Time.time;
            _lastLower = lower.transform.position;
        }
        if (mode != TetherMode.Offer) _confirmed = true;
        if (mode == TetherMode.Pull && _pullAt < 0f) _pullAt = Time.time;
        var dx = upper.transform.position.x - lower.transform.position.x;
        if (_direction == 0 || Mathf.Abs(dx) > .1f) {
            _direction = Mathf.Abs(dx) > .1f ? System.Math.Sign(dx) : upper.transform.lossyScale.x < 0f ? -1 : 1;
        }
        Vector2 current = lower.transform.position;
        if (Pulling) {
            if (heading.sqrMagnitude < .0001f) heading = current - _lastLower;
            if (remaining < 0f) remaining = Vector2.Distance(current, upper.transform.position) - 1.2f;
            _arrival = TetherMotion.Arrival(remaining, grab);
            _scale = grab ? Mathf.Lerp(1f, .49f, _arrival) : 1f;
            var angle = heading.sqrMagnitude < .00001f ? _tilt :
                _direction * Mathf.Atan2(heading.y, Mathf.Abs(heading.x)) * Mathf.Rad2Deg;
            var target = Mathf.Clamp(angle, -62f, 62f) * (1f - _arrival);
            _tilt = Mathf.LerpAngle(_tilt, target, 1f - Mathf.Exp(-Time.deltaTime * 24f));
        }
        _lastLower = current;
        Draw(hero, -1f);
    }

    internal void Land() {
        if (Pulling) _releasedAt = Time.time;
        else Clear();
    }

    internal void Recover(HeroController hero) {
        var release = (Time.time - _releasedAt) * TetherMotion.Fps;
        if (release >= TetherMotion.Recovery || _upper == null || !_upper.activeInHierarchy ||
            _lower == null || !_lower.activeInHierarchy) {
            Clear();
            return;
        }
        Draw(hero, release);
    }

    private void Draw(HeroController hero, float release) {
        if (_upper == null || _lower == null) return;
        var frame = _pullAt >= 0f ? TetherMotion.PullFrame(Time.time - _pullAt) :
            TetherMotion.CastFrame(Time.time - _offeredAt, _confirmed);
        try {
            var upper = TetherMotion.Upper(frame, release, _arrival);
            var lower = TetherMotion.Lower(frame, release, _arrival);
            ShowPose(_upper, ref _upperPose, upper, -_direction);
            var recoil = Mathf.Sin(Mathf.Clamp01((frame - TetherMotion.Hit) / 15f) * Mathf.PI);
            if (_upperPose != null) _upperPose.Lean(-_direction * 6.5f * recoil, 1f,
                Vector2.right * (_direction * .086f * recoil));
            ShowPose(_lower, ref _lowerPose, lower, _direction);
            if (_lowerPose != null) _lowerPose.Lean(_tilt, _scale);
            _thread.Draw(hero, _upper, _lower, frame, release, _tilt, _scale, _arrival);
        } catch (Exception error) {
            Clear();
            if (_failed) return;
            _failed = true;
            Logger.Warn($"Tether visuals unavailable: {error.Message}");
        }
    }

    private static void ShowPose(GameObject actor, ref CoopPose? pose, TetherCue? cue, int facing) {
        if (cue is not { } value) {
            if (pose != null) pose.End();
            pose = null;
            return;
        }
        if (pose == null) pose = CoopPose.Begin(actor, "SSMP Tether");
        if (pose != null) pose.Draw(value.Clip, value.Seconds, facing);
    }

    internal void Clear() {
        if (_upperPose != null) _upperPose.End();
        if (_lowerPose != null) _lowerPose.End();
        _thread.Clear();
        _upperPose = _lowerPose = null;
        _upper = _lower = null;
        _offer = null;
        _direction = 0;
        _tilt = _arrival = 0f;
        _scale = 1f;
        _confirmed = false;
        _pullAt = _releasedAt = -1f;
    }
}
