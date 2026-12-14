using UnityEngine;

namespace SSMP.Game.Client.Save;

internal sealed class TetherSilk {
    private const int Segments = 14;
    private LineRenderer? _line;

    internal void Draw(HeroController hero, GameObject anchor, GameObject? partner, bool handhold = false) {
        if (_line == null) {
            var source = hero.transform.Find("Tool Effects/Linecaster Thread Loose");
            if (source == null || !source.TryGetComponent<MeshRenderer>(out var renderer) ||
                renderer.sharedMaterial == null) return;
            var silk = new GameObject("Co-op silk") { layer = hero.gameObject.layer };
            _line = silk.AddComponent<LineRenderer>();
            _line.sharedMaterial = renderer.sharedMaterial;
            _line.useWorldSpace = true;
            _line.positionCount = Segments + 1;
            _line.startWidth = .04f;
            _line.endWidth = .023f;
        }

        var start = anchor.transform.position + Vector3.up * .2f;
        var end = partner != null ? partner.transform.position + Vector3.up * .2f :
            start + new Vector3(.14f * Mathf.Sin(Time.time * 4f), -1.7f, 0f);
        var slack = partner != null ? .18f : .07f;
        if (handhold) {
            var inward = Vector3.ClampMagnitude((end - start) * .35f, .35f);
            start += inward;
            end -= inward;
            slack = Mathf.Min(.5f, Vector3.Distance(start, end) * .23f) + .035f * Mathf.Sin(4f * Time.time);
        }
        for (var i = 0; i <= Segments; i++) {
            var t = (float) i / Segments;
            var point = Vector3.Lerp(start, end, t);
            point.y -= Mathf.Sin(t * Mathf.PI) * slack;
            point.x += Mathf.Sin(t * Mathf.PI) * .04f * Mathf.Sin(7f * Time.time + 6f * t);
            point.z = hero.transform.position.z - .02f;
            _line.SetPosition(i, point);
        }
    }

    internal void Clear() {
        if (_line == null) return;
        _line.enabled = false;
        Object.Destroy(_line.gameObject);
        _line = null;
    }
}
