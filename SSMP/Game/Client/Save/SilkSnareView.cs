using System.Collections.Generic;
using HutongGames.PlayMaker.Actions;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal sealed class SilkSnareView {
    private const int LoopPoints = 47;
    private const float Unwind = 70f / 60f;
    private readonly Vector3[] _path = new Vector3[LoopPoints];
    private readonly List<Vector3> _vertices = new(864);
    private readonly List<Color32> _colors = new(864);
    private readonly List<int> _indices = new(2580);
    private GameObject? _root;
    private Mesh? _mesh;
    private Material? _material;
    private int _soundStage;

    internal void Draw(Vector3 centre, Vector3 left, Vector3 right, float age, float sinceLanding, float radius) {
        if (_root == null && !Prepare()) return;
        var scale = Mathf.Clamp(radius / .57f, .72f, 1.8f);
        centre.z -= .14f;
        _root!.transform.position = centre;
        _vertices.Clear();
        _colors.Clear();
        _indices.Clear();

        var frame = age * 60f;
        var grounded = sinceLanding * 60f;
        var pull = Mathf.SmoothStep(0f, 1f, (frame - 2f) / 12f);
        var burst = Mathf.Clamp01((grounded - 70f) / 13f);
        if (pull < 1f) {
            Retract(left - centre, pull);
            Retract(right - centre, pull);
        }
        if (burst < 1f) Wrap(frame, grounded, scale, pull, burst);
        if (grounded >= 0f) Scatter(grounded, scale);
        _mesh!.Clear();
        if (_vertices.Count != 0) {
            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colors);
            _mesh.SetTriangles(_indices, 0);
        }
        Sound(centre, age, sinceLanding);
    }

    private bool Prepare() {
        Clear();
        var shader = Shader.Find("Sprites/Default");
        if (shader == null) return false;
        _root = new GameObject("SSMP silk snare");
        _material = new Material(shader);
        _mesh = new Mesh { name = "Silk threads" };
        _mesh.MarkDynamic();
        _root.AddComponent<MeshFilter>().sharedMesh = _mesh;
        var renderer = _root.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = _material;
        renderer.sortingOrder = 6;
        return true;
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
                _path[j] = new Vector3(scale * (offset.x + x * cos - y * sin),
                    scale * (offset.y + x * sin + y * cos), depth > .12f ? .22f : 0f);
            }
            var alpha = (i < 5 ? .97f : .50f) * (1f - burst) * progress;
            Stroke(LoopPoints, (i is 1 or 3 ? .057f : .028f) * scale, new Color(1f, .966f, .864f, alpha));
        }
    }

    private void Retract(Vector3 start, float pull) {
        start.z = -.01f;
        for (var i = 0; i < 23; i++) {
            var t = i / 22f;
            _path[i] = (start * (1f - t) + Vector3.up * (.37f * Mathf.Sin(t * Mathf.PI))) * (1f - pull);
        }
        Stroke(23, .039f, new Color(1f, .98f, .84f, 1f - pull * pull));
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
            _path[0] = scale * (origin + d * (.4f + t * (1.1f + .29f * (i % 4))) - Vector3.up * (.48f * t * t));
            _path[1] = _path[0] + d * (.16f * scale * (1f - t));
            Stroke(2, .035f * (1f + .4f * (i % 3)), new Color(1f, .925f, .74f, 1f - t));
        }
        if (grounded >= 11f) return;
        var width = Vector3.right * (2f * scale * Mathf.Clamp01(grounded / 10f));
        _path[0] = scale * origin - width;
        _path[1] = scale * origin + width;
        Stroke(2, .047f, new Color(1f, .98f, .86f, Mathf.Sin(grounded * Mathf.PI / 11f)));
    }

    private void Stroke(int count, float width, Color32 color) {
        for (var i = 0; i < count; i++) {
            var delta = _path[i + 1 == count ? i : i + 1] - _path[i == 0 ? 0 : i - 1];
            var normal = new Vector3(-delta.y, delta.x).normalized * (width * .5f);
            var index = _vertices.Count;
            _vertices.Add(_path[i] - normal);
            _vertices.Add(_path[i] + normal);
            _colors.Add(color);
            _colors.Add(color);
            if (i == 0) continue;
            _indices.Add(index - 2);
            _indices.Add(index - 1);
            _indices.Add(index);
            _indices.Add(index);
            _indices.Add(index - 1);
            _indices.Add(index + 1);
        }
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
        if (_root != null) {
            _root.SetActive(false);
            Object.Destroy(_root);
        }
        if (_material != null) Object.Destroy(_material);
        if (_mesh != null) Object.Destroy(_mesh);
        _root = null;
        _mesh = null;
        _material = null;
        _soundStage = 0;
    }
}
