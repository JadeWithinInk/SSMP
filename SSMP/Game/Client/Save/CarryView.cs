using System.IO;
using SSMP.Game.Client.Skin;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SSMP.Game.Client.Save;

internal sealed class CarryView {
    private const float Shift = .14f;
    private const float Scoop = .28f;
    private static Sprite? _maskSprite, _cloakSprite;
    private static Color32[]? _cloth;
    private CloakRenderer? _rider;
    private Sprite? _dyed;
    private int? _colour;
    private CourierHat _style;
    private GameObject? _root;
    private Material? _ink;
    private MeshRenderer? _body;
    private MeshRenderer _carrier = null!, _changing = null!;
    private tk2dSpriteAnimator _animator = null!;
    private tk2dSpriteAnimator? _riderAnimator;
    private MeshFilter _figure = null!, _copy = null!;
    private SpriteRenderer _mask = null!, _cloak = null!, _hat = null!;
    private readonly LineRenderer[] _silk = new LineRenderer[6];
    private readonly LineRenderer[] _limbs = new LineRenderer[4];
    private Vector3 _last, _pickup;
    private float _start, _lowerAt, _lowerFrom, _side;
    private float _stride, _speed, _rise, _swing, _swingSpeed, _previousSpeed, _fall;
    private CoopPose? _throwPose;
    private int _throwDirection;
    internal bool Tossing => _throwDirection != 0;
    internal bool Lowering { get; private set; }

    internal void Show(GameObject carrier, GameObject rider) {
        if (_root == null || _carrier == null || _carrier.gameObject != carrier || _body == null ||
            _body.gameObject != rider || Lowering) {
            Clear();
            if (!Prepare(carrier, rider)) return;
        }
        Draw(Time.time - _start);
    }

    internal void CatchFromTether(GameObject carrier, GameObject rider) {
        Clear();
        if (!Prepare(carrier, rider)) return;
        _pickup += Vector3.up * .38f;
        _start -= Shift + .016f;
        Draw(Time.time - _start);
    }

    internal void Lower() {
        if (_root == null || Lowering) return;
        Lowering = true;
        _lowerAt = Time.time;
        _lowerFrom = Mathf.Min(Shift + Scoop, _lowerAt - _start);
    }

    internal void Launch(int direction) {
        if (_root == null || _body == null || _carrier == null || Lowering) return;
        Draw(Shift + Scoop);
        _throwDirection = direction;
        _lowerAt = Time.time;
        Lowering = true;
        _throwPose = CoopPose.Begin(_carrier.gameObject, "SSMP Throw");
        DrawLaunch(0f);
    }

    private void DrawLaunch(float elapsed) {
        var side = _throwDirection;
        if (_throwPose != null) {
            if (elapsed < .16f) _throwPose.Draw("NeedleThrow Throwing", elapsed, side);
            else _throwPose.Draw("NeedleThrow Catch", elapsed - .16f, side);
        }
        var root = _root!.transform;
        var point = _body!.transform.position;
        var arc = Mathf.Clamp01(elapsed / .18f);
        root.localScale = new Vector3(side, 1f, 1f);
        root.position = point + new Vector3(.16f * side, -.61f, -.08f);
        if (_riderAnimator != null && _riderAnimator.CurrentClip?.name is
            "Silk Charge Antic" or "Silk Charge Antic Zap" or "Silk Charge" or "Silk Charge Zap") {
            if (_mask.enabled) SetVisible(false);
            root.localRotation = Quaternion.identity;
            DrawFigure(point, 1f, side);
            return;
        }
        if (elapsed < .18f) {
            root.localRotation = Quaternion.Euler(0f, 0f, side * 18f * Mathf.Sin(arc * Mathf.PI));
            var slack = Mathf.Clamp01(1f - elapsed / .09f);
            WindSilk(_cloak.transform.localRotation, root.InverseTransformPoint(
                _carrier.transform.position + new Vector3(.2f * side, -.35f, -.08f)), slack, 0f);
            for (var i = 0; i < _limbs.Length; i++) {
                var limb = _limbs[i];
                var angle = -.9f * Mathf.Sin(arc * Mathf.PI) + (i % 2 == 0 ? -.15f : .12f);
                Dangle(limb, limb.GetPosition(0), angle, i < 2 ? .375f : .35f);
            }
            return;
        }

        if (_mask.enabled) SetVisible(false);
        root.localRotation = Quaternion.identity;
        var size = Mathf.SmoothStep(.53f, 1f, (elapsed - .18f) / .11f);
        DrawFigure(point + Vector3.down * (.92f * (1f - size)), size, side);
    }

    private void DrawFigure(Vector3 point, float size, float side) {
        _copy.sharedMesh = _figure.sharedMesh;
        _changing.sharedMaterial = _body!.sharedMaterial;
        _changing.enabled = true;
        var scale = _body.transform.lossyScale * size;
        scale.x *= side;
        _changing.transform.localScale = scale;
        _changing.transform.position = point + Vector3.back * .08f;
    }

    internal bool Finish() {
        if (!Lowering || _root == null || _body == null || _carrier == null || !_body.enabled || !_body.gameObject.activeInHierarchy ||
            !_carrier.enabled || !_carrier.gameObject.activeInHierarchy || !_body.forceRenderingOff ||
            _carrier.forceRenderingOff && _throwPose == null) return false;
        if (Tossing) {
            var elapsed = Time.time - _lowerAt;
            if (elapsed >= .29f) return false;
            DrawLaunch(elapsed);
            return true;
        }
        var phase = _lowerFrom - (Time.time - _lowerAt) * 1.55f;
        if (phase <= 0f || (_body.transform.position - _carrier.transform.position).sqrMagnitude > 12f) return false;
        Draw(phase);
        return true;
    }

    private void Draw(float phase) {
        var visible = _carrier.enabled && !_carrier.forceRenderingOff && _body!.enabled;
        if (_root!.activeSelf != visible) _root.SetActive(visible);
        if (!visible) return;
        var point = _carrier.transform.position;
        var step = point - _last;
        _last = point;
        var dt = Mathf.Clamp(Time.deltaTime, .001f, .05f);
        var vx = Mathf.Clamp(step.x / dt, -15f, 15f);
        var damping = 1f - Mathf.Exp(-16f * dt);
        _stride += Mathf.Abs(step.x) * 2.6f;
        _speed = Mathf.Lerp(_speed, Mathf.Clamp01(Mathf.Abs(vx) / 9f), damping);
        _rise = Mathf.Lerp(_rise, Mathf.Clamp(step.y / (dt * 13f), -1f, 1f), damping);
        var falling = _animator != null && _animator.CurrentClip?.name is "Fall" or "Weak Fall";
        _fall = Mathf.MoveTowards(_fall, falling ? 1f : 0f, dt * (falling ? 18f : 10f));
        var facing = -Mathf.Sign(_carrier.transform.lossyScale.x);
        _side = Mathf.MoveTowards(_side, facing, dt * 15f);
        var side = Mathf.Sign(_side);
        var beat = Mathf.Sin(_stride) * _speed;
        var load = Mathf.SmoothStep(0f, 1f, (phase - Shift) / Scoop);
        var bob = .032f * beat + .012f * Mathf.Sin(Time.time * 4f);
        var turn = 1f - Mathf.Abs(_side);
        var waist = point + new Vector3((.16f + .24f * _fall) * _side,
            -.61f + bob - .10f * _speed - .10f * turn - .32f * _fall, -.08f);
        var origin = Lowering ? _body!.transform.position : _pickup;
        var rest = origin + new Vector3(0f, -.96f, -.08f);
        var root = _root.transform;
        var arc = Mathf.Sin(load * Mathf.PI);
        root.position = Vector3.Lerp(rest, waist, load) + Vector3.up * (.22f * arc);
        root.localScale = new Vector3(side, 1f, 1f);

        var growing = phase < Shift;
        _changing.enabled = growing;
        if (growing) {
            var size = Mathf.SmoothStep(1f, .49f, phase / Shift);
            DrawFigure(origin + Vector3.down * (1.54f * (1f - size)), size, side);
            if (_mask.enabled) SetVisible(false);
            return;
        }

        if (!_mask.enabled) SetVisible(true);
        UpdateColour();
        var snap = (vx - _previousSpeed) * .24f;
        _previousSpeed = vx;
        _swingSpeed -= snap;
        _swingSpeed += (-85f * _swing - 11f * _swingSpeed) * dt;
        _swing = Mathf.Clamp(_swing + _swingSpeed * dt, -.54f, .54f);
        var sway = _swing * side - .21f * _speed + .085f * beat;
        var pitch = load * (-4f + 3f * beat + 6f * _rise);
        var torso = Quaternion.Euler(0, 0, 90f * (1f - load) + pitch);
        _cloak.transform.localRotation = torso;
        _cloak.transform.localScale = new Vector3(.74f + .26f * load, 1f, 1f);
        var neck = torso * new Vector3(.49f + .08f * load, .015f, 0f);
        neck.y += .07f * load + .03f * beat - .05f * _fall;
        neck.x *= 1f - turn;
        _mask.transform.localPosition = neck;
        _mask.transform.localRotation = Quaternion.Euler(0, 0, pitch * .6f - 8f * load - 5f * sway);
        for (var i = 0; i < _limbs.Length; i++) {
            var rear = i < 2;
            var near = i % 2 == 0;
            var spread = near ? -.073f : .073f;
            var hanging = torso * new Vector3((rear ? -.31f : .32f) + spread, -.13f);
            var upright = new Vector3((rear ? .08f : .19f) * (near ? -1f : 1f), rear ? -.21f : .12f);
            var joint = Vector3.Lerp(upright, hanging, load);
            joint.x *= 1f - turn;
            var angle = (near ? -.12f : .1f) + sway * (rear ? 1.05f : .78f) - .09f * _rise;
            Dangle(_limbs[i], joint, angle, rear ? .375f : .35f);
        }
        var shoulder = root.InverseTransformPoint(point + new Vector3(-.04f * side, -.26f - .19f * _fall, -.08f));
        WindSilk(torso, shoulder, load, turn);
    }

    private void WindSilk(Quaternion torso, Vector3 shoulder, float load, float turn) {
        var bind = Mathf.SmoothStep(0f, 1f, load * 1.6f);
        var wrap = Mathf.SmoothStep(0f, 1f, (load - .13f) * 1.6f);
        var a = torso * new Vector3(-.225f, .24f);
        var b = torso * new Vector3(.095f, .238f);
        var c = torso * new Vector3(.105f, -.225f);
        var d = torso * new Vector3(-.255f, -.259f);
        var slack = Vector3.down * (.32f * (1f - load) + .045f + .035f * turn);
        var fork = shoulder + new Vector3(-.09f, -.045f);
        Arc(_silk[0], shoulder, (shoulder + b) * .5f + slack * 1.55f, b, bind);
        Arc(_silk[1], fork, (fork + a) * .5f + slack, a, bind);
        Arc(_silk[2], a, torso * new Vector3(-.245f, -.138f), c, wrap);
        Arc(_silk[3], torso * new Vector3(-.18f, .25f), torso * new Vector3(-.205f, -.16f),
            torso * new Vector3(.16f, -.21f), wrap);
        Arc(_silk[4], b, torso * new Vector3(.094f, -.135f), d, bind);
        Arc(_silk[5], torso * new Vector3(.043f, .254f), torso * new Vector3(.05f, -.125f),
            torso * new Vector3(-.306f, -.23f), bind);
    }

    private static void Arc(LineRenderer line, Vector3 start, Vector3 bend, Vector3 end, float extent) {
        line.enabled = extent > 0f;
        if (!line.enabled) return;
        var count = line.positionCount;
        var step = extent / (count - 1);
        for (var i = 0; i < count; i++) {
            var t = step * i;
            line.SetPosition(i, Vector3.Lerp(Vector3.Lerp(start, bend, t), Vector3.Lerp(bend, end, t), t));
        }
    }

    private void SetVisible(bool show) {
        _mask.enabled = _cloak.enabled = show;
        if (!show) _hat.enabled = false;
        foreach (var strand in _silk) strand.enabled = show;
        foreach (var limb in _limbs) limb.enabled = show;
    }

    private static void Dangle(LineRenderer limb, Vector3 joint, float angle, float length) {
        var middle = joint + new Vector3(Mathf.Sin(angle), -Mathf.Cos(angle)) * (length * .55f);
        var tip = middle + new Vector3(Mathf.Sin(angle - .17f), -Mathf.Cos(angle - .17f)) * (length * .45f);
        limb.SetPosition(0, joint);
        limb.SetPosition(1, middle);
        limb.SetPosition(2, tip);
    }

    private static bool LoadArt() {
        if (_maskSprite != null && _cloakSprite != null) return true;
        using var stream = typeof(CarryView).Assembly.GetManifestResourceStream("SSMP.Resource.carry-rider.png");
        if (stream == null) return false;
        using var reader = new BinaryReader(stream);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        if (!texture.LoadImage(reader.ReadBytes((int) stream.Length))) {
            Object.Destroy(texture);
            return false;
        }
        var pixels = texture.GetPixels32();
        _cloth = new Color32[256 * 256];
        for (var row = 0; row < 256; row++) {
            System.Array.Copy(pixels, row * 512 + 256, _cloth, row * 256, 256);
        }
        texture.Apply(false, true);
        var pivot = new Vector2(.5f, .5f);
        _maskSprite = Sprite.Create(texture, new Rect(0, 0, 256, 256), pivot, 249f, 0, SpriteMeshType.FullRect);
        _cloakSprite = Sprite.Create(texture, new Rect(256, 0, 256, 256), pivot, 230f, 0, SpriteMeshType.FullRect);
        return true;
    }

    private void UpdateColour() {
        var rgb = _rider != null ? _rider.Colour : null;
        var style = _rider != null ? _rider.Hat : CourierHat.None;
        HatRenderer.Wear(_hat, style, .54f, .54f);
        if (_colour == rgb && _style == style) return;
        ReleaseColour();
        _colour = rgb;
        _style = style;
        _cloak.sprite = _cloakSprite;
        var selected = rgb ?? CloakPalette.Original;
        if ((selected == CloakPalette.Original && style == CourierHat.None) || _cloth == null) return;

        var palette = CloakPalette.For(selected);
        var main = CloakColours.ToColor(palette.Main);
        var shadow = CloakColours.ToColor(palette.Shadow);
        var trim = CloakColours.ToColor(style.TrimRgb());
        var image = new Color32[_cloth.Length];
        var edge = -1;
        for (var i = 0; i < image.Length; i++) {
            var p = _cloth[i];
            if (i % 256 == 0) edge = -1;
            if (edge < 0 && p.a > 128 && p.r > 55) edge = i;
            if (style != CourierHat.None && edge >= 0 && i - edge is >= 6 and < 11 && p.r > 55) {
                image[i] = new Color32(trim.r, trim.g, trim.b, p.a);
                continue;
            }
            var dark = p.b * 2 > p.r;
            var c = dark ? shadow : main;
            var maximum = dark ? 97 : 128;
            byte Scale(byte component) => (byte) Mathf.Min(255, component * p.r / maximum);
            image[i] = new Color32(Scale(c.r), Scale(c.g), Scale(c.b), p.a);
        }

        var texture = new Texture2D(256, 256, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(image);
        texture.Apply(true, true);
        _dyed = Sprite.Create(texture, new Rect(0, 0, 256, 256), new Vector2(.5f, .5f), 230f, 0, SpriteMeshType.FullRect);
        _cloak.sprite = _dyed;
    }

    private void ReleaseColour() {
        if (_dyed != null) {
            Object.Destroy(_dyed.texture);
            Object.Destroy(_dyed);
        }
        _dyed = null;
        _colour = null;
        _style = CourierHat.None;
    }

    private bool Prepare(GameObject carrier, GameObject rider) {
        if (!carrier.TryGetComponent<MeshRenderer>(out _carrier) ||
            !rider.TryGetComponent<MeshRenderer>(out var body) || body.forceRenderingOff ||
            !rider.TryGetComponent<MeshFilter>(out _figure) || !LoadArt()) return false;
        var shader = Shader.Find("Sprites/Default");
        if (shader == null) return false;
        _animator = carrier.GetComponent<tk2dSpriteAnimator>();
        _riderAnimator = rider.GetComponent<tk2dSpriteAnimator>();
        _ink = new Material(shader);
        _root = new GameObject("SSMP Carry") { layer = carrier.layer };
        _changing = Part<MeshRenderer>("Change", 2);
        _copy = _changing.gameObject.AddComponent<MeshFilter>();
        CloakRenderer.Follow(_changing.gameObject, rider);
        _rider = rider.GetComponent<CloakRenderer>();
        _cloak = Part<SpriteRenderer>("Cloak", 2);
        _cloak.sprite = _cloakSprite;
        _mask = Part<SpriteRenderer>("Mask", 4);
        _mask.sprite = _maskSprite;
        _mask.transform.localScale = new Vector3(1.04f, .94f, 1f);
        _hat = Part<SpriteRenderer>("Hat", 5);
        _hat.transform.SetParent(_mask.transform, false);
        _hat.transform.localPosition = new Vector3(.105f, -.237f, -.01f);
        _hat.transform.localRotation = Quaternion.Euler(0f, 0f, -7f);
        for (var i = 0; i < _limbs.Length; i++) {
            _limbs[i] = Stroke(i < 2 ? "Foot" : "Hand", 1, 3, .102f, .078f);
        }
        for (var i = 0; i < _silk.Length; i++) {
            var fine = i % 2 == 1;
            var width = fine ? .016f : .034f;
            var line = _silk[i] = Stroke("Carry silk", 3, 13, width, width * .82f);
            line.numCornerVertices = 0;
            line.startColor = line.endColor = new Color32(220, 219, 208, fine ? (byte) 175 : (byte) 239);
        }
        _last = carrier.transform.position;
        _pickup = rider.transform.position;
        _side = -Mathf.Sign(carrier.transform.lossyScale.x);
        _start = Time.time;
        _stride = _speed = _rise = _swing = _swingSpeed = _previousSpeed = _fall = 0f;
        _body = body;
        _body.forceRenderingOff = true;
        return true;
    }

    private T Part<T>(string name, int order) where T : Renderer {
        var part = new GameObject(name) { layer = _root!.layer };
        part.transform.SetParent(_root.transform, false);
        var renderer = part.AddComponent<T>();
        renderer.sortingLayerID = _carrier.sortingLayerID;
        renderer.sortingOrder = _carrier.sortingOrder + order;
        return renderer;
    }

    private LineRenderer Stroke(string name, int order, int count, float start, float end) {
        var line = Part<LineRenderer>(name, order);
        line.sharedMaterial = _ink;
        line.useWorldSpace = false;
        line.numCornerVertices = line.numCapVertices = 6;
        line.startColor = line.endColor = Color.black;
        line.startWidth = start;
        line.endWidth = end;
        line.positionCount = count;
        return line;
    }

    internal void Clear() {
        if (_throwPose != null) _throwPose.End();
        _throwPose = null;
        _throwDirection = 0;
        if (_body != null) _body.forceRenderingOff = false;
        _body = null;
        _riderAnimator = null;
        _rider = null;
        ReleaseColour();
        Lowering = false;
        if (_root != null) {
            _root.SetActive(false);
            Object.Destroy(_root);
        }
        if (_ink != null) Object.Destroy(_ink);
        _root = null;
        _ink = null;
    }
}
