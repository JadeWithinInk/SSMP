using UnityEngine;
using static UnityEngine.Mathf;

namespace SSMP.Game.Client.Save;

internal sealed class BraceLift() : SilkMesh("SSMP brace lift", 8) {
    internal void Draw(Vector3 origin, float facing, float phase) {
        if (!Begin(origin + Vector3.back * .15f)) return;
        var head = 1f - Pow(1f - Clamp01(phase / .74f), 2f);
        var tail = SmoothStep(0f, 1f, phase);
        var fade = 1f - phase * phase;
        for (var strand = 0; strand < 2; strand++) {
            for (var i = 0; i <= 24; i++) {
                var u = Lerp(tail, head, i / 24f);
                var angle = Lerp(.15f, 2.16f, u);
                var radius = 1.28f + .12f * Sin(u * PI) - strand * .16f;
                Path[i] = new Vector3(facing * Cos(angle) * radius, Sin(angle) * radius - .18f);
            }
            Stroke(25, .12f, Silver, .22f * fade, 1f);
            Stroke(25, strand == 0 ? .046f : .018f, White, fade, 1f);
        }
        Glint(Vector3.up * .72f, Vector3.up, Vector3.right, .46f * (1f - head), Silver, fade);
        Glint(Path[24], Vector3.up, Vector3.right, .18f, White, fade);
        Finish();
    }

    internal void Clear() => DisposeMesh();
}
