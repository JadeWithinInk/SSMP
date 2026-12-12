using System;
using System.IO;
using SSMP.Internals;
using UnityEngine;

namespace SSMP.Animation.Effects;

internal sealed class Linecaster : AnimationEffect {
    internal static readonly Linecaster Instance = new();
    private static readonly string[] Lures = [
        "linecaster_lure", "linecaster_lure_venom", "lava_lure", "lava_lure_venom", "locket_lure", "locket_lure_venom"
    ];

    private static PlayMakerFSM? _tools;
    private static Transform? _reel;
    private static Transform? _loose;
    private static Transform? _mid1;
    private static Transform? _mid2;
    private static Action<byte[]>? _send;
    private static bool _shown;
    private static float _next;
    private static tk2dSpriteCollectionData? _sheet;
    private static float _nextLookup;

    internal static void Watch(HeroController hero, Action<byte[]> send) {
        _tools = Array.Find(hero.GetComponents<PlayMakerFSM>(), fsm => fsm.FsmName == "Tool Attacks");
        var root = hero.gameObject.transform;
        _reel = root.Find("Tool Effects/Linecaster Reel Point");
        _loose = root.Find("Tool Effects/Linecaster Thread Loose");
        _mid1 = root.Find("Tool Effects/Linecaster Thread Loose/Mid 1");
        _mid2 = root.Find("Tool Effects/Linecaster Thread Loose/Mid 2");
        _send = send;
        _shown = false;
        _next = 0;
    }

    internal static void Tick() {
        if (_send == null || _tools == null || _reel == null || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 0.05f;
        var lure = _tools.FsmVariables.FindFsmGameObject("Linecaster Lure")?.Value;
        if (lure == null || !lure.activeInHierarchy || !lure.TryGetComponent<tk2dSprite>(out var sprite) ||
            sprite.Collection == null || sprite.spriteId < 0 || sprite.spriteId >= sprite.Collection.spriteDefinitions.Length) {
            if (_shown) _send([0]);
            _shown = false;
            return;
        }

        var index = Array.IndexOf(Lures, sprite.Collection.spriteDefinitions[sprite.spriteId].name);
        if (index < 0) return;
        _sheet = sprite.Collection;
        var start = _reel.position;
        var attach = lure.transform.Find("Thread Attach Point");
        var end = attach != null ? attach.position : lure.transform.position;
        var loose = _loose != null && _loose.gameObject.activeInHierarchy && _mid1 != null && _mid2 != null;
        using var stream = new MemoryStream(43);
        using var writer = new BinaryWriter(stream);
        writer.Write((byte) (index + 1));
        writer.Write((ushort) (lure.transform.eulerAngles.z * 100));
        Write(start);
        Write(loose ? _mid1!.position : Vector3.Lerp(start, end, 1f / 3f));
        Write(loose ? _mid2!.position : Vector3.Lerp(start, end, 2f / 3f));
        Write(end);
        Write(lure.transform.position);
        _shown = true;
        _send(stream.ToArray());

        void Write(Vector3 point) {
            writer.Write(point.x);
            writer.Write(point.y);
        }
    }

    public override byte[]? GetEffectInfo() => null;

    public override void Play(GameObject playerObject, CrestType crestType, byte[]? effectInfo) {
        if (effectInfo is [0]) {
            Reset(playerObject);
            return;
        }

        if (effectInfo is not { Length: 43 } || effectInfo[0] < 1 || effectInfo[0] > Lures.Length) return;
        if (_sheet == null && Time.unscaledTime >= _nextLookup) {
            _nextLookup = Time.unscaledTime + 2f;
            _sheet = Array.Find(Resources.FindObjectsOfTypeAll<tk2dSpriteCollectionData>(),
                s => s != null && s.GetSpriteIdByName(Lures[0], -1) >= 0);
        }

        if (_sheet == null) return;
        var id = _sheet.GetSpriteIdByName(Lures[effectInfo[0] - 1], -1);
        if (id < 0) return;
        using var reader = new BinaryReader(new MemoryStream(effectInfo, 1, 42));
        var angle = reader.ReadUInt16() / 100f;
        var origin = playerObject.transform.position;
        var points = new Vector3[5];
        for (var i = 0; i < points.Length; i++) {
            points[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), origin.z - 0.01f);
            if (!((points[i] - origin).sqrMagnitude < 40000f)) return;
        }

        if (!playerObject.TryGetComponent<LinecasterView>(out var view)) view = playerObject.AddComponent<LinecasterView>();
        view.Show(_sheet, id, angle, points);
    }

    internal static void Reset(GameObject playerObject) {
        if (playerObject.TryGetComponent<LinecasterView>(out var view)) view.Hide();
    }
}

internal sealed class LinecasterView : MonoBehaviour {
    private tk2dSprite? _lure;
    private LineRenderer? _thread;
    private float _until;

    internal void Show(tk2dSpriteCollectionData sheet, int id, float angle, Vector3[] points) {
        if (_lure == null) {
            var figure = new GameObject("Remote lure");
            figure.transform.SetParent(transform, false);
            figure.layer = gameObject.layer;
            _lure = tk2dBaseSprite.AddComponent<tk2dSprite>(figure, sheet, id);
            var line = new GameObject("Remote silk");
            line.transform.SetParent(transform, false);
            line.layer = gameObject.layer;
            _thread = line.AddComponent<LineRenderer>();
            _thread.useWorldSpace = true;
            _thread.positionCount = 13;
            _thread.widthMultiplier = 0.025f;
            var source = HeroController.SilentInstance?.gameObject.transform.Find("Tool Effects/Linecaster Thread Loose");
            if (source != null && source.TryGetComponent<MeshRenderer>(out var renderer)) {
                _thread.sharedMaterial = renderer.sharedMaterial;
            }
        }

        _until = Time.unscaledTime + 0.45f;
        _lure.gameObject.SetActive(true);
        _lure.SetSprite(sheet, id);
        _lure.transform.SetPositionAndRotation(points[4], Quaternion.Euler(0f, 0f, angle));
        _thread!.enabled = true;
        for (var i = 0; i <= 12; i++) {
            var t = i / 12f;
            var u = 1f - t;
            _thread.SetPosition(i, u * u * u * points[0] + 3f * u * u * t * points[1] +
                3f * u * t * t * points[2] + t * t * t * points[3]);
        }
    }

    private void Update() {
        if (_until > 0f && Time.unscaledTime > _until) Hide();
    }

    internal void Hide() {
        _until = 0f;
        if (_lure != null) _lure.gameObject.SetActive(false);
        if (_thread != null) _thread.enabled = false;
    }
}
