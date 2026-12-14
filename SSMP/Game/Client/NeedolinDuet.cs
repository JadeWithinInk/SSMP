using System.Collections.Generic;
using SSMP.Game.Client.Save;
using UnityEngine;

namespace SSMP.Game.Client;

internal sealed class NeedolinDuet {
    private const int Segments = 16;
    private static readonly List<(GameObject Player, Vector3 Position)> Players = [];
    private static NeedolinDuet? _current;
    private readonly List<LineRenderer> _threads = [];
    private readonly GameObject _root;
    private readonly Material? _silk;
    private readonly ParticleSystem? _sparks;
    private readonly AudioSource? _harmony;
    private readonly float _started;
    private readonly float _sounded;
    private float _nextSpark;

    internal static void Update(bool enabled) {
        var hero = HeroController.SilentInstance;
        if (!enabled || !NeedolinCoop.HasRemotePerformers || hero == null || !hero.isActiveAndEnabled) {
            Clear();
            return;
        }

        Players.Clear();
        var local = hero.gameObject;
        if (HeroPerformanceRegion.IsPerforming) {
            Players.Add((local, local.transform.position));
        }
        foreach (var performer in NeedolinCoop.RemotePerformerValues) {
            var player = performer.Object;
            if (player != null && player.activeInHierarchy) {
                Players.Add((player, player.transform.position));
            }
        }

        Players.Sort(static (a, b) => a.Position.x == b.Position.x
            ? a.Position.y.CompareTo(b.Position.y)
            : a.Position.x.CompareTo(b.Position.x));
        var count = 0;
        for (var i = 1; i < Players.Count; i++) {
            var (player, end) = Players[i];
            var link = new DuetLink();
            for (var j = i - 1; j >= 0; j--) {
                var delta = (Vector2) (end - Players[j].Position);
                if (delta.x > DuetLink.Range) break;
                link.Consider(j, delta.sqrMagnitude);
            }
            if (link.Nearest is not { } nearest) continue;

            var (partner, start) = Players[nearest];
            if (_current == null || _current._root == null) {
                _current = new NeedolinDuet(local, player == local ? partner : player);
            }
            _current.Draw(count++, start, end);
        }
        Players.Clear();

        if (count == 0 || _current == null) {
            Clear();
            return;
        }
        _current.FinishFrame(count);
    }

    private void FinishFrame(int count) {
        for (var i = count; i < _threads.Count; i++) {
            _threads[i].enabled = false;
        }
        if (Time.time >= _nextSpark) _nextSpark = Time.time + 0.16f;
        if (_harmony != null && _harmony.isPlaying) {
            var t = Mathf.Clamp01((Time.unscaledTime - _sounded) / 0.55f);
            _harmony.volume = 0.12f * Mathf.Sin(t * Mathf.PI);
            if (t >= 1f) _harmony.Stop();
        }
    }

    private NeedolinDuet(GameObject local, GameObject partner) {
        _root = new GameObject("Needolin duet") { layer = local.layer };
        _root.SetActive(false);
        _started = _nextSpark = Time.time;
        var thread = local.transform.Find("Tool Effects/Linecaster Thread Loose");
        if (thread != null && thread.TryGetComponent<MeshRenderer>(out var mesh)) {
            _silk = mesh.sharedMaterial;
        }
        var glow = local.transform.Find("Bind Effects/Pt Heal");
        if (glow != null && glow.TryGetComponent<ParticleSystemRenderer>(out var renderer)) {
            _sparks = _root.AddComponent<ParticleSystem>();
            _root.GetComponent<ParticleSystemRenderer>().sharedMaterial = renderer.sharedMaterial;
            var main = _sparks.main;
            main.playOnAwake = false;
            main.maxParticles = 32;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = _sparks.emission;
            emission.enabled = false;
            var size = _sparks.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));
        }
        _root.SetActive(true);
        if (_sparks != null) _sparks.Play(false);

        var song = partner.GetComponentInChildren<NeedolinRemoteAudioPlayer>();
        if (song == null || !song.IsPlaying || !song.LoopSource.isPlaying) return;
        var source = song.LoopSource;
        if (source.clip == null || source.mute || source.volume <= 0f) return;
        _root.transform.position = partner.transform.position;
        _harmony = _root.AddComponent<AudioSource>();
        _harmony.playOnAwake = false;
        _harmony.outputAudioMixerGroup = source.outputAudioMixerGroup;
        _harmony.spatialBlend = source.spatialBlend;
        _harmony.maxDistance = source.maxDistance;
        _harmony.minDistance = source.minDistance;
        _harmony.volume = 0f;
        _harmony.pitch = 2f;
        _harmony.clip = source.clip;
        _harmony.timeSamples = source.timeSamples;
        _sounded = Time.unscaledTime;
        _harmony.Play();
    }

    private void Draw(int index, Vector3 start, Vector3 end) {
        if (_silk != null && index == _threads.Count) {
            var strand = new GameObject("Duet silk") { layer = _root.layer };
            strand.transform.SetParent(_root.transform, false);
            var line = strand.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = Segments + 1;
            line.sharedMaterial = _silk;
            _threads.Add(line);
        }

        var age = Time.time - _started;
        var wave = age * 5f + index;
        start.z -= 0.01f;
        end.z -= 0.01f;
        if (index < _threads.Count) {
            var line = _threads[index];
            line.enabled = true;
            line.widthMultiplier = Mathf.Clamp01(age * 5f) * (0.018f + 0.004f * Mathf.Sin(wave));
            for (var i = 0; i <= Segments; i++) {
                var t = (float) i / Segments;
                var lift = Mathf.Sin(t * Mathf.PI) * (0.18f + 0.08f * Mathf.Sin(wave - t * 6f));
                line.SetPosition(i, Vector3.Lerp(start, end, t) + Vector3.up * lift);
            }
        }

        if (_sparks != null && Time.time >= _nextSpark) {
            var t = 0.5f + 0.42f * Mathf.Sin(wave);
            _sparks.Emit(new ParticleSystem.EmitParams {
                position = Vector3.Lerp(start, end, t) + Vector3.up * 0.16f,
                velocity = new Vector3(0.14f * Mathf.Cos(wave), 0.55f, 0f),
                startSize = 0.12f, startLifetime = 0.75f, startColor = Color.white
            }, 1);
        }
    }

    internal static void Clear() {
        Players.Clear();
        if (_current != null && _current._root != null) {
            _current._root.SetActive(false);
            Object.Destroy(_current._root);
        }
        _current = null;
    }
}
