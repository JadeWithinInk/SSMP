using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SSMP.Game.Client.Save;

internal abstract class SilkMesh(string name, int order) {
    protected static readonly Color White = new(1f, .995f, .963f);
    protected static readonly Color Silver = new(.71f, .91f, 1f);
    protected static readonly Color Gold = new(1f, .753f, .373f);
    private const int MaxPoints = 81;
    protected readonly Vector3[] Path = new Vector3[MaxPoints];
    private readonly List<Vector3> _vertices = new(1536);
    private readonly List<Color32> _colors = new(1536);
    private readonly List<int> _indices = new(4608);
    private static readonly Vector2[] Ring = MakeRing();
    private static readonly float[]?[] Tapers = new float[MaxPoints + 1][];
    private GameObject? _root;
    private Mesh? _mesh;
    private Material? _material;

    private static Vector2[] MakeRing() {
        var circle = new Vector2[48];
        for (var i = 0; i < circle.Length; i++) {
            var angle = 2f * Mathf.PI * i / circle.Length;
            circle[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        return circle;
    }

    protected bool Begin(Vector3 centre, bool mirror = false) {
        if (_root == null) {
            DisposeMesh();
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) return false;
            _root = new GameObject(name);
            _material = new Material(shader);
            _mesh = new Mesh { name = name };
            _mesh.MarkDynamic();
            _root.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var renderer = _root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _material;
            renderer.sortingOrder = order;
        }
        _root.transform.position = centre;
        if (mirror || _root.transform.localScale.x < 0f) {
            _root.transform.localScale = mirror ? new Vector3(-1f, 1f, 1f) : Vector3.one;
        }
        _vertices.Clear();
        _colors.Clear();
        _indices.Clear();
        return true;
    }

    protected void Finish() {
        _mesh!.Clear();
        if (_vertices.Count == 0) return;
        _mesh.SetVertices(_vertices);
        _mesh.SetColors(_colors);
        _mesh.SetTriangles(_indices, 0);
    }

    private void Vertex(Vector3 position, Color32 color) {
        _vertices.Add(position);
        _colors.Add(color);
    }

    protected void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color) {
        Triangle(a, b, c, color, color, color);
    }

    protected void Triangle(Vector2 a, Vector2 b, Vector2 c, Color first, Color second, Color third) {
        var index = _vertices.Count;
        Vertex(a, first);
        Vertex(b, second);
        Vertex(c, third);
        _indices.Add(index);
        _indices.Add(index + 1);
        _indices.Add(index + 2);
    }

    protected void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color left, Color right) {
        Vertex(a, left);
        Vertex(d, right);
        Vertex(b, left);
        Vertex(c, right);
        Join(_vertices.Count - 2);
    }

    private void Join(int index) {
        _indices.Add(index - 2);
        _indices.Add(index - 1);
        _indices.Add(index);
        _indices.Add(index);
        _indices.Add(index - 1);
        _indices.Add(index + 1);
    }

    private static float[] MakeTaper(int count) {
        var scales = new float[count];
        for (var i = 1; i < count - 1; i++) {
            scales[i] = Mathf.Pow(Mathf.Sin(Mathf.PI * i / (count - 1)), .62f);
        }
        return scales;
    }

    protected void Stroke(int count, float width, Color color, float alpha = 1f, float taper = 0f) {
        if (alpha <= .001f || width < .0005f) return;
        color.a *= alpha;
        Color32 tint = color;
        var scales = taper > 0f ? Tapers[count] ??= MakeTaper(count) : null;
        for (var i = 0; i < count; i++) {
            var delta = Path[i + 1 == count ? i : i + 1] - Path[i == 0 ? 0 : i - 1];
            var scale = scales == null ? 1f : Mathf.Lerp(1f, scales[i], taper);
            var normal = new Vector3(-delta.y, delta.x).normalized * (width * .5f * scale);
            var index = _vertices.Count;
            Vertex(Path[i] - normal, tint);
            Vertex(Path[i] + normal, tint);
            if (i != 0) Join(index);
        }
    }

    protected void GridVertex(Vector3 point, Color32 color, int row, int column, int columns) {
        var index = _vertices.Count;
        Vertex(point, color);
        if (row == 0 || column == 0) return;
        var prev = index - columns;
        _indices.Add(prev - 1);
        _indices.Add(prev);
        _indices.Add(index);
        _indices.Add(prev - 1);
        _indices.Add(index);
        _indices.Add(index - 1);
    }

    protected void Glow(Vector3 point, Vector3 axis, Vector3 normal, float width, float height, Color hue, float alpha) {
        if (alpha <= .001f) return;
        var small = width < .18f;
        var count = small ? 8 : 24;
        var bands = small ? 2 : 5;
        axis *= width;
        normal *= height;
        for (var row = 0; row <= bands; row++) {
            var radius = (float) row / bands;
            var fade = 1f - radius;
            hue.a = alpha * fade * fade * fade;
            Color32 color = hue;
            for (var i = 0; i <= count; i++) {
                var v = Ring[i * Ring.Length / count % Ring.Length];
                GridVertex(point + (axis * v.x + normal * v.y) * radius, color, row, i, count + 1);
            }
        }
    }

    protected void Glint(Vector3 point, Vector3 axis, Vector3 normal, float size, Color hue, float alpha) {
        if (alpha <= .001f || size <= .001f) return;
        Glow(point, axis, normal, size * 1.8f, size * 1.8f, hue, alpha * .48f);
        var tint = White;
        tint.a = alpha;
        var start = _vertices.Count;
        Vertex(point, tint);
        for (var i = 0; i <= 16; i++) {
            var v = Ring[i * 3 % Ring.Length];
            var radius = size * (i % 4 == 0 ? 1f : i % 2 == 0 ? .15f : .22f);
            Vertex(point + (axis * (.77f * v.x) + normal * v.y) * radius, tint);
            if (i == 0) continue;
            _indices.Add(start);
            _indices.Add(start + i);
            _indices.Add(start + i + 1);
        }
    }

    internal void Hide() {
        if (_mesh != null) _mesh.Clear();
    }

    protected void DisposeMesh() {
        if (_root != null) {
            _root.SetActive(false);
            Object.Destroy(_root);
        }
        if (_material != null) Object.Destroy(_material);
        if (_mesh != null) Object.Destroy(_mesh);
        _root = null;
        _mesh = null;
        _material = null;
    }
}
