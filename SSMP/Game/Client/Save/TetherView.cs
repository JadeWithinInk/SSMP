using System;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal sealed class TetherView(Action<Vector3> burst) {
    private readonly TetherThread _thread = new();
    private GameObject? _upper, _lower;
    private CoopPose? _upperPose, _lowerPose;
    private string? _offer;
    private float _offeredAt;
    private float _askedAt = -1f;
    private float _pullAt = -1f;
    private float _releasedAt = -1f;
    private int _direction;
    private bool _failed;

    internal bool Pulling => _pullAt >= 0f && _releasedAt < 0f;
    internal bool Recovering => _releasedAt >= 0f;

    internal void Show(HeroController hero, GameObject upper, GameObject? lower, string token, TetherMode mode) {
        if (upper != _upper || token != _offer || Recovering) {
            Clear();
            _upper = upper;
            _offer = token;
            _offeredAt = Time.time;
        }
        if (_lower != lower) {
            if (_lowerPose != null) _lowerPose.End();
            _lowerPose = null;
            _lower = lower;
        }
        if (mode == TetherMode.Request && _askedAt < 0f) _askedAt = Time.time;
        if (mode == TetherMode.Pull && _pullAt < 0f) _pullAt = Time.time;
        var dx = lower == null ? 0f : upper.transform.position.x - lower.transform.position.x;
        if (_direction == 0 || Mathf.Abs(dx) > .1f) {
            _direction = Mathf.Abs(dx) > .1f ? System.Math.Sign(dx) : upper.transform.lossyScale.x < 0f ? -1 : 1;
        }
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
        if (_upper == null) return;
        var frame = _pullAt >= 0f ? TetherMotion.PullFrame(Time.time - _pullAt) :
            _askedAt >= 0f ? TetherMotion.CatchFrame(Time.time - _askedAt) : TetherMotion.OfferFrame(Time.time - _offeredAt);
        try {
            ShowPose(_upper, ref _upperPose, TetherMotion.Upper(frame, release), -_direction);
            if (_lower != null) ShowPose(_lower, ref _lowerPose, TetherMotion.Lower(frame, release), _direction);
            _thread.Draw(hero, _upper, _lower, frame, release, burst);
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
        _askedAt = _pullAt = _releasedAt = -1f;
    }
}
