using HutongGames.PlayMaker.Actions;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal sealed class SilkSnareView : SilkMesh {
    private const int LoopPoints = 47;
    private const float Unwind = 70f / 60f;
    private int _soundStage;

    internal SilkSnareView() : base("SSMP silk snare", 6) { }

    internal void Draw(Vector3 centre, Vector3 left, Vector3 right, float age, float sinceLanding, float radius) {
        var scale = Mathf.Clamp(radius / .57f, .72f, 1.8f);
        centre.z -= .14f;
        if (!Begin(centre)) return;
        var frame = age * 60f;
        var grounded = sinceLanding * 60f;
        var burst = Mathf.Clamp01((grounded - 70f) / 13f);
        if (frame < 15f) {
            var axis = new Vector3(right.x - left.x, right.y - left.y).normalized;
            var normal = new Vector3(-axis.y, axis.x);
            var inset = axis * Mathf.Min(.329f, Vector2.Distance(left, right) * .22f);
            Retract(left - centre + inset, axis, normal, frame);
            Retract(right - centre - inset, -axis, -normal, frame);
        }
        if (burst < 1f) Wrap(frame, grounded, scale, Mathf.SmoothStep(0f, 1f, (frame - 2f) / 12f), burst);
        if (grounded >= 0f) Scatter(grounded, scale);
        Finish();
        Sound(centre, age, sinceLanding);
    }

    private void Wrap(float frame, float grounded, float scale, float pull, float burst) {
        var twist = grounded > 30f ? .064f * Mathf.Sin(frame * .52f) : 0f;
        for (var i = 0; i < 7; i++) {
            var progress = Mathf.Clamp01((frame - 2f - i * .88f) / 8f);
            if (progress <= 0f) continue;
            var tilt = i == 6 ? 1.25f : (i < 3 ? .51f : -.46f) + (i % 3 - 1) * .084f + twist;
            var cos = Mathf.Cos(tilt);
            var sin = Mathf.Sin(tilt);
            var offset = new Vector2(.12f + burst * (i % 2 == 0 ? 1 : -1), .055f + burst * Mathf.Sin(i * 3.7f));
            for (var j = 0; j < LoopPoints; j++) {
                var a = Mathf.PI * (2f * j * progress / (LoopPoints - 1) + i % 2);
                var depth = Mathf.Sin(a);
                var x = (.775f + .47f * (1f - pull) + burst * .55f) * Mathf.Cos(a);
                var y = .164f * depth + (i % 3 - 1) * .172f;
                Path[j] = new Vector3(scale * (offset.x + x * cos - y * sin),
                    scale * (offset.y + x * sin + y * cos), depth > .12f ? .22f : 0f);
            }
            var alpha = (i < 5 ? .97f : .50f) * (1f - burst) * progress;
            Stroke(LoopPoints, (i is 1 or 3 ? .057f : .028f) * scale, new Color(1f, .966f, .864f, alpha));
        }
    }

    private void Retract(Vector3 start, Vector3 axis, Vector3 normal, float frame) {
        var t = Mathf.Clamp01(frame / 15f);
        var remaining = 1f - Mathf.SmoothStep(0f, 1f, t);
        var arch = Mathf.Sin(Mathf.PI * t);
        start.z = -.02f;
        var tip = start * remaining;
        for (var strand = -1; strand <= 1; strand++) {
            var bow = strand * (.15f + .29f * arch);
            for (var i = 0; i <= 33; i++) {
                var u = i / 33f;
                Path[i] = tip * (1f - u) + normal *
                    (Mathf.Sin(u * Mathf.PI) * (bow + .11f * Mathf.Sin(u * 7f + t * 5f)) * remaining);
            }
            Stroke(34, strand == 0 ? .076f : .024f, White, 1f - t * t, 1f);
        }
        Glint(tip, axis, normal, .13f + .14f * arch, Color.Lerp(Silver, White, t), 1f - t * t);
    }

    private void Scatter(float grounded, float scale) {
        var escaping = grounded >= 70f;
        var frame = escaping ? grounded - 70f : grounded;
        if (frame >= 22f) return;
        var origin = escaping ? Vector3.zero : Vector3.down * .52f;
        for (var i = 0; i < 25; i++) {
            var t = frame / (15f + i % 8);
            if (t >= 1f) continue;
            var a = i * 2.39996f;
            var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a));
            if (!escaping) d = new Vector3(d.x * 1.5f, Mathf.Abs(d.y) * .68f);
            Path[0] = scale * (origin + d * (.4f + t * (1.1f + .29f * (i % 4))) - Vector3.up * (.48f * t * t));
            Path[1] = Path[0] + d * (.16f * scale * (1f - t));
            Stroke(2, .035f * (1f + .4f * (i % 3)), new Color(1f, .925f, .74f, 1f - t));
        }
        if (grounded >= 11f) return;
        var width = Vector3.right * (2f * scale * Mathf.Clamp01(grounded / 10f));
        Path[0] = scale * origin - width;
        Path[1] = scale * origin + width;
        Stroke(2, .047f, new Color(1f, .98f, .86f, Mathf.Sin(grounded * Mathf.PI / 11f)));
    }

    private void Sound(Vector3 centre, float age, float grounded) {
        var stage = grounded >= Unwind ? 3 : grounded >= 0f ? 2 : 1;
        if (stage <= _soundStage) return;
        _soundStage = stage;
        if ((stage == 1 ? age : stage == 2 ? grounded : grounded - Unwind) > .18f) return;
        try {
            var clip = stage == 2 ? GlobalSettings.Audio.ObjectSpikeLandAudioTable?.SelectClip(false) : BindClip(stage == 1);
            if (clip == null) return;
            var pitch = stage == 1 ? 1.2f : stage == 2 ? .78f : 1.12f;
            var sound = new AudioEvent { Clip = clip, PitchMin = pitch, PitchMax = pitch, Volume = .55f };
            sound.SpawnAndPlayOneShot(centre);
        } catch (System.Exception error) {
            SSMP.Logging.Logger.Warn($"Silk snare sound unavailable: {error.Message}");
        }
    }

    private static AudioClip? BindClip(bool catching) {
        var hero = HeroController.SilentInstance;
        if (hero == null) return null;
        var bind = hero.gameObject.LocateMyFSM("Bind");
        if (bind == null || bind.GetStateOrNull(catching ? "Check Grounded" : "Remove Silk?") is not { } state)
            return null;
        foreach (var action in state.Actions) {
            if (catching && action is AudioPlayerOneShotSingle shot) return shot.audioClip.value as AudioClip;
            if (!catching && action is PlayAudioEvent snap) return snap.audioClip.value as AudioClip;
        }
        return null;
    }

    internal void Clear() {
        _soundStage = 0;
        DisposeMesh();
    }
}
