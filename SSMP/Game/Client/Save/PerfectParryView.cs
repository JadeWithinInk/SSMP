using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed class PerfectParryView(Vector3 first, Vector3 second, float started) : SilkMesh("SSMP perfect parry", 10) {
    private int _notes;

    internal bool Draw(float now) {
        var age = now - started;
        if (age >= .54f) return false;
        var centre = (first + second) * .5f;
        centre.z -= .22f;
        try {
            var notes = age >= .205f ? 2 : age >= .125f ? 1 : 0;
            if (notes > _notes) {
                _notes = notes;
                if (age < .32f) Chime(centre, notes == 2);
            }
            if (!Begin(centre)) return false;
            var span = new Vector3(second.x - first.x, second.y - first.y);
            var axis = span.sqrMagnitude < .01f ? Vector3.right : span.normalized;
            var normal = new Vector3(-axis.y, axis.x);
            var radius = Max(.56f, span.magnitude * .5f);
            var pull = SmoothStep(0f, 1f, age / .14f);
            var bloom = Clamp01((age - .12f) / .42f);
            var fade = 1f - SmoothStep(0f, 1f, bloom);
            for (var side = -1; side <= 1; side += 2) {
                var start = axis * (side * radius * (1f - SmoothStep(0f, 1f, bloom * 1.8f)));
                for (var i = 0; i <= 32; i++) {
                    var u = i / 32f;
                    var bow = Sin(PI * u) * (.19f * (1f - pull) + .035f * Sin(12f * u + age * 46f));
                    Path[i] = start * u + normal * (side * bow);
                }
                Stroke(33, .23f, Gold, .31f * fade);
                Stroke(33, .075f, Gold, fade);
                Stroke(33, .035f, White, fade);
                var spot = axis * (side * radius * (1f - pull));
                Glow(spot, axis, normal, 1.4f, .47f, Gold, fade);
                Glint(spot, axis, normal, .33f, Gold, fade);
                if (age >= .12f) {
                    var size = .6f + .72f * SmoothStep(0f, 1f, bloom * 3f);
                    for (var i = 0; i <= 56; i++) {
                        var t = i * PI / 28f;
                        Path[i] = size * (axis * Sin(t) + normal * (.31f * Sin(2f * t) + side * .18f * Sin(t)));
                    }
                    Stroke(57, .085f, Gold, fade);
                    Stroke(57, .033f, White, fade);
                }
            }
            if (age >= .12f) {
                Glow(Vector3.zero, axis, normal, 1.48f, 1.15f, Gold, fade);
                Glint(Vector3.zero, axis, normal, .76f, White, fade);
                for (var i = 0; i < 16; i++) {
                    var ray = axis * Cos(i * 2.4f) + normal * Sin(i * 2.4f);
                    Path[0] = ray * ((.7f + .25f * (i % 4)) * (1f - fade) + .15f);
                    Path[1] = Path[0] + ray * (.32f * fade);
                    Stroke(2, .034f, i % 2 == 0 ? Gold : White, fade);
                }
            }
            Finish();
            return true;
        } catch (System.Exception error) {
            SSMP.Logging.Logger.Warn($"Perfect parry display unavailable: {error.Message}");
            return false;
        }
    }

    private static void Chime(Vector3 centre, bool echo) {
        var sound = GlobalSettings.Effects.NailClashParrySound;
        if (sound.Clip == null) return;
        sound.PitchMin = sound.PitchMax = echo ? 1.32f : .88f;
        sound.Volume *= echo ? .58f : .78f;
        sound.SpawnAndPlayOneShot(centre);
    }

    internal void Clear() => DisposeMesh();
}
