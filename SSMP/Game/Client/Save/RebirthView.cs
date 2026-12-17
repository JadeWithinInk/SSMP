using System;
using System.IO;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal sealed class RebirthView {
    private static AudioClip? _release;
    private static float _lastSound = float.NegativeInfinity;
    private readonly RebirthSilk _silk = new();
    private readonly GameObject? _actor;
    private readonly Vector3 _centre;
    private readonly float _start = Time.time;
    private CoopPose? _pose;
    private Vector3 _rest;
    private bool _finishedPose;

    internal ushort? Member { get; }

    internal RebirthView(ushort? member, GameObject? actor, Vector3 centre) {
        Member = member;
        _actor = actor;
        _centre = centre;
        PlaySound(centre);
    }

    internal bool Tick() {
        var age = Time.time - _start;
        if (age >= CocoonRebirth.Duration || age < 0f) return false;
        _silk.Draw(_centre, age);
        if (!_finishedPose) DrawPose(age);
        return true;
    }

    private void DrawPose(float age) {
        if (_actor == null || !_actor.activeInHierarchy || CocoonRebirth.Pose(age) is not { } frame) {
            FinishPose();
            return;
        }
        var root = _actor.transform;
        var movement = _pose == null ? 0f : (root.position - _rest).sqrMagnitude;
        if (!_actor.TryGetComponent<tk2dSpriteAnimator>(out var animator) ||
            !CocoonRebirth.CanPose(animator.CurrentClip?.name, ((Vector2) (root.position - _centre)).sqrMagnitude,
                movement)) {
            if (_pose != null || age > .10f) FinishPose();
            return;
        }
        if (_pose == null) {
            _pose = CoopPose.Begin(_actor, "SSMP cocoon rise");
            _rest = root.position;
        }
        if (_pose == null) {
            FinishPose();
            return;
        }
        _pose.transform.position = root.position + Vector3.up * frame.Height;
        _pose.Draw(frame.Clip, frame.Seconds, root.lossyScale.x < 0f ? 1 : -1);
    }

    private void FinishPose() {
        _finishedPose = true;
        if (_pose != null) _pose.End();
        _pose = null;
    }

    internal void Clear() {
        FinishPose();
        _silk.Clear();
    }

    internal static void PlaySound(Vector3 at) {
        try {
            if (Time.unscaledTime - _lastSound < .10f) return;
            if (_release == null) {
                using var stream = typeof(RebirthView).Assembly.GetManifestResourceStream("SSMP.Resource.cocoon-release.pcm");
                if (stream == null) return;
                using var reader = new BinaryReader(stream);
                var samples = new float[stream.Length / 2];
                for (var i = 0; i < samples.Length; i++) samples[i] = reader.ReadInt16() / 32768f;
                var clip = AudioClip.Create("SSMP cocoon release", samples.Length, 1, 24000, false);
                if (!clip.SetData(samples, 0)) {
                    UnityEngine.Object.Destroy(clip);
                    return;
                }
                _release = clip;
            }
            var sound = new AudioEvent { Clip = _release, PitchMin = 1f, PitchMax = 1f, Volume = .80f };
            sound.SpawnAndPlayOneShot(at);
            _lastSound = Time.unscaledTime;
        } catch (Exception error) {
            Logger.Warn($"Cocoon release sound unavailable: {error.Message}");
        }
    }
}
