using System;
using System.Collections.Generic;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Skin;

[DisallowMultipleComponent]
internal sealed class CloakRenderer : MonoBehaviour {
    private static readonly int MainTex = Shader.PropertyToID("_MainTex");
    private static readonly List<tk2dSprite> Parts = [];
    private MeshRenderer _renderer = null!;
    private MeshFilter _filter = null!;
    private tk2dSprite? _sprite;
    private CloakRenderer? _source;
    private bool _local;
    private int? _remote;
    private tk2dSpriteCollectionData? _sheet;
    private bool _body;
    private Texture? _atlas;
    private int _painted;
    private Vector4 _region;
    private RenderTexture? _tile;
    private Mesh? _drawing;
    private Mesh? _original;
    private Camera? _camera;
    private int _frame;
    private bool _perMaterial;
    private readonly MaterialPropertyBlock _before = new();
    private readonly MaterialPropertyBlock _during = new();
    private readonly List<Vector2> _uv = new(4);
    private readonly List<Vector3> _vertices = new(4);
    private readonly List<Color32> _colours = new(4);
    private readonly List<int> _triangles = new(6);

    public int? Colour => _source != null ? _source.Colour : _local ? CloakColours.SelectedRgb : _remote;

    private static CloakRenderer On(GameObject target) =>
        target.TryGetComponent<CloakRenderer>(out var found) ? found : target.AddComponent<CloakRenderer>();

    public static void AttachLocal(GameObject target) {
        var cloak = On(target);
        cloak._local = true;
        cloak._source = null;
    }

    public static void SetRemote(GameObject target, int? rgb) {
        var cloak = On(target);
        cloak._local = false;
        cloak._source = null;
        cloak._remote = rgb;
    }

    public static void Follow(GameObject target, GameObject player) {
        if (target == player || !player.TryGetComponent<CloakRenderer>(out var source)) {
            return;
        }

        var cloak = On(target);
        cloak._local = false;
        cloak._source = source;
    }

    public static void FollowCopies(GameObject player, GameObject copy) {
        copy.GetComponentsInChildren(true, Parts);
        foreach (var sprite in Parts) {
            if (sprite.Collection != null && IsBody(sprite.Collection.name)) {
                Follow(sprite.gameObject, player);
            }
        }
        Parts.Clear();
    }

    private static bool IsBody(string sheet) =>
        sheet == "Knight" || sheet.StartsWith("Knight" + CopyUtil.SheetCopyMark, StringComparison.Ordinal) ||
        sheet.StartsWith("Hornet CrestWeapon", StringComparison.Ordinal) ||
        sheet == "Hornet Cln" || sheet == "Hornet_Needolin_Windy";

    private void Awake() {
        _renderer = GetComponent<MeshRenderer>();
        _filter = GetComponent<MeshFilter>();
        _sprite = GetComponent<tk2dSprite>();
    }

    private void OnEnable() {
        Camera.onPreCull += Prepare;
        Camera.onPostRender += Finish;
    }

    private void OnDisable() {
        Camera.onPreCull -= Prepare;
        Camera.onPostRender -= Finish;
        Restore();
        if (_tile != null) {
            _tile.Release();
            Destroy(_tile);
            _tile = null;
            _atlas = null;
        }
        if (_drawing != null) {
            Destroy(_drawing);
            _drawing = null;
        }
    }

    private void Prepare(Camera camera) {
        if (_original != null && _frame != Time.frameCount) {
            Restore();
        }

        if (_original != null || Colour is not { } rgb || rgb == CloakPalette.Original ||
            _renderer == null || !_renderer.enabled || _renderer.forceRenderingOff || _filter == null ||
            (camera.cullingMask & (1 << gameObject.layer)) == 0) {
            return;
        }

        try {
            var sprite = _sprite != null ? _sprite : _source != null ? _source._sprite : null;
            if (sprite == null || sprite.Collection == null) {
                return;
            }

            if (_sheet != sprite.Collection) {
                _sheet = sprite.Collection;
                _body = IsBody(_sheet.name);
            }

            var material = _renderer.sharedMaterial;
            var mesh = _filter.sharedMesh;
            if (!_body || material == null || material.mainTexture is not Texture2D atlas ||
                mesh == null || mesh.subMeshCount != 1 || !DrawTile(mesh, atlas, rgb)) {
                return;
            }

            // Outlines and co-op poses can still be drawing the original mesh and atlas.
            if (_drawing == null) {
                _drawing = new Mesh { name = "SSMP cloak frame" };
                _drawing.MarkDynamic();
            }

            mesh.GetVertices(_vertices);
            mesh.GetColors(_colours);
            mesh.GetTriangles(_triangles, 0);
            _drawing.Clear();
            _drawing.SetVertices(_vertices);
            _drawing.SetColors(_colours);
            _drawing.SetTriangles(_triangles, 0, false);
            _drawing.SetUVs(0, _uv);
            _drawing.bounds = mesh.bounds;

            _renderer.GetPropertyBlock(_before, 0);
            _perMaterial = !_before.isEmpty;
            if (_perMaterial) {
                _renderer.GetPropertyBlock(_during, 0);
            } else {
                _renderer.GetPropertyBlock(_before);
                _renderer.GetPropertyBlock(_during);
            }

            _during.SetTexture(MainTex, _tile);
            _camera = camera;
            _frame = Time.frameCount;
            _original = mesh;
            _filter.sharedMesh = _drawing;
            SetBlock(_during);
        } catch (Exception e) {
            enabled = false;
            Logger.Warn($"Could not render the cloak on {name}: {e.Message}");
        }
    }

    private bool DrawTile(Mesh mesh, Texture atlas, int rgb) {
        mesh.GetUVs(0, _uv);
        var min = Vector2.one;
        var max = Vector2.zero;
        foreach (var uv in _uv) {
            min = Vector2.Min(min, uv);
            max = Vector2.Max(max, uv);
        }

        var w = atlas.width;
        var h = atlas.height;
        var x = Mathf.FloorToInt(min.x * w) - 2;
        var y = Mathf.FloorToInt(min.y * h) - 2;
        var width = Mathf.CeilToInt(max.x * w) - x + 2;
        var height = Mathf.CeilToInt(max.y * h) - y + 2;
        if (width is <= 4 or > 1024 || height is <= 4 or > 1024) {
            return false;
        }

        if (_tile == null || _tile.width < width || _tile.height < height) {
            var tw = Mathf.Max(_tile == null ? 0 : _tile.width, Mathf.NextPowerOfTwo(width));
            var th = Mathf.Max(_tile == null ? 0 : _tile.height, Mathf.NextPowerOfTwo(height));
            if (_tile != null) {
                _tile.Release();
                Destroy(_tile);
            }
            _tile = new RenderTexture(tw, th, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default) {
                name = "SSMP cloak tile", filterMode = atlas.filterMode, wrapMode = TextureWrapMode.Clamp
            };
            _atlas = null;
        }

        var region = new Vector4((float) x / w, (float) y / h, (float) _tile.width / w, (float) _tile.height / h);
        if (atlas != _atlas || region != _region || rgb != _painted || !_tile.IsCreated()) {
            if (!CloakShader.Draw(atlas, _tile, region, rgb)) {
                return false;
            }

            _atlas = atlas;
            _region = region;
            _painted = rgb;
        }

        for (var i = 0; i < _uv.Count; i++) {
            var uv = _uv[i];
            _uv[i] = new Vector2((uv.x * w - x) / _tile.width, (uv.y * h - y) / _tile.height);
        }

        return true;
    }

    private void Finish(Camera camera) {
        if (_camera == camera) {
            Restore();
        }
    }

    private void SetBlock(MaterialPropertyBlock? block) {
        if (_perMaterial) {
            _renderer.SetPropertyBlock(block, 0);
        } else {
            _renderer.SetPropertyBlock(block);
        }
    }

    private void Restore() {
        if (_original != null && _filter != null && _filter.sharedMesh == _drawing) {
            _filter.sharedMesh = _original;
        }

        if (_original != null && _renderer != null) {
            SetBlock(_before.isEmpty ? null : _before);
        }

        _original = null;
        _camera = null;
    }
}
