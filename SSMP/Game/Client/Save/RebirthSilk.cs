using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed class RebirthSilk : SilkMesh {
    private static readonly Color Pearl = new(1f, .9f, .71f);

    internal RebirthSilk() : base("SSMP cocoon silk", 9) { }

    internal void Draw(Vector3 centre, float time) {
        if (!Begin(centre + Vector3.back * .16f)) return;
        var flash = 1f - Clamp01(time / .19f);
        if (flash > 0f) {
            Glow(Vector3.zero, Vector3.right, Vector3.up, 2.45f, 2.76f, Pearl, flash * .94f);
            Glow(Vector3.zero, Vector3.right, Vector3.up, 3.12f, .37f, White, flash);
            Glint(Vector3.zero, Vector3.up, Vector3.right, 1.17f * flash, White, flash);
        }
        Unwind(time);
        Motes(time);
        Gather(time);
        Finish();
    }

    private static float Variety(int i) => Repeat(i * .618034f, 1f);

    private void Unwind(float time) {
        const int steps = 22;
        for (var i = 0; i < 20; i++) {
            var side = i % 2 == 0 ? -1 : 1;
            var spread = Variety(i + 1);
            var u = Clamp01((time - .07f * Variety(i * 7)) / (.42f + spread * .46f));
            if (u >= 1f) continue;
            var tail = SmoothStep(0f, .96f, u * 1.32f);
            var head = 1f - Pow(1f - u, 3.4f);
            var band = (Variety(i * 3) - .5f) * 1.85f;
            for (var j = 0; j <= steps; j++) {
                var p = (float) j / steps;
                var v = Lerp(tail, head, p);
                var phase = v * (5f + spread * 5f) + i * 2.21f + u * 4.7f;
                var x = .51f * (2f * p - 1f) * (1f - head) +
                    v * (1.6f + spread * 2.04f + .48f * Sin(phase));
                var y = band * (1f - v) + v * (.72f + 2.45f * Variety(i * 5) + .48f * Cos(phase)) -
                    .93f * u * u + .11f * Sin(PI * p);
                Path[j] = new Vector3(side * x, y);
            }
            var fade = 1f - SmoothStep(0f, 1f, u);
            var width = .016f + .026f * Variety(i * 9);
            Stroke(steps + 1, width * 3.5f, Silver, .23f * fade, 1f);
            Stroke(steps + 1, width, White, fade, .93f);
        }
    }

    private void Motes(float time) {
        for (var i = 1; i <= 54; i++) {
            var u = (time - Variety(i * 7) * .165f) / (.45f + .82f * Variety(i * 4));
            if (u is < 0f or >= 1f) continue;
            var rise = 1f - Pow(1f - u, 3f);
            var drift = 7f * u + i;
            var x = (Variety(i) - .5f) * 7.24f;
            var y = .49f + 3.04f * Variety(i * 3);
            var point = new Vector3((x + .23f * Sin(drift)) * rise, (y + .17f * Cos(drift)) * rise - 1.28f * u * u);
            var axis = new Vector3(x, y - u * u * 6f).normalized;
            var normal = new Vector3(-axis.y, axis.x);
            var radius = .016f + .039f * Variety(i * 11);
            var fade = 1f - u * u;
            if (i % 6 == 0) {
                Glint(point, axis, normal, radius * 2.5f, Pearl, fade);
            } else {
                var extent = radius * (1.6f + 5f * (1f - rise));
                Path[0] = point - axis * extent;
                Path[1] = point + normal * (radius * .46f);
                Path[2] = point + axis * extent;
                Stroke(3, radius, White, fade, .94f);
            }
        }
    }

    private void Gather(float time) {
        var settle = Clamp01((time - CocoonRebirth.Landing) / .26f);
        if (settle is > 0f and < 1f) {
            Glow(Vector3.down * .94f, Vector3.right, Vector3.up, 1.9f * Sqrt(settle), .32f, Pearl, 1f - settle);
        }
        for (var i = 0; i < 3; i++) {
            var t = (time - .22f - .079f * i) / .72f;
            if (t is <= 0f or >= 1f) continue;
            for (var j = 0; j <= 32; j++) {
                var v = Lerp(t * t, 1f - Pow(1f - t, 3f), j / 32f);
                var turn = v * 5.9f + i * 2.1f;
                Path[j] = new Vector3((1.24f - .75f * v) * Cos(turn),
                    -.91f + (2.42f + .31f * i) * v - .2f * Sin(turn));
            }
            var fade = Sin(t * PI);
            Stroke(33, .1f, Pearl, .24f * fade, 1f);
            Stroke(33, .028f, White, fade, 1f);
        }
    }

    internal void Clear() => DisposeMesh();
}
