using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace SSMP.Game.Client.Skin;

internal static class HatRenderer {
    private readonly record struct Anchor(float X, float Y, float Angle, bool Right);

    private static readonly Dictionary<(string, int, int), Anchor> Anchors = ReadAnchors();
    private static readonly Sprite?[,] Hats = new Sprite?[2, 4];

    private static Dictionary<(string, int, int), Anchor> ReadAnchors() {
        var result = new Dictionary<(string, int, int), Anchor>();
        using var file = typeof(HatRenderer).Assembly.GetManifestResourceStream("SSMP.HatAnchors")!;
        using var reader = new StreamReader(file);
        while (reader.ReadLine() is { } line) {
            var fields = line.Split(',');
            var key = (fields[0], int.Parse(fields[1], CultureInfo.InvariantCulture),
                int.Parse(fields[2], CultureInfo.InvariantCulture));
            result.Add(key, new Anchor(Number(fields[3]), Number(fields[4]), Number(fields[5]),
                fields.Length > 6 && fields[6] == "R"));
        }
        return result;

        static float Number(string value) => float.Parse(value, CultureInfo.InvariantCulture);
    }

    private static Sprite? Art(CourierHat hat, bool right) {
        var side = right ? 1 : 0;
        var index = (int) hat - 1;
        if (Hats[side, index] != null) return Hats[side, index];
        using var file = typeof(HatRenderer).Assembly.GetManifestResourceStream(right ? "SSMP.Hats" : "SSMP.HatsLeft")!;
        using var reader = new BinaryReader(file);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) {
            name = "SSMP courier hats", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
        };
        if (!texture.LoadImage(reader.ReadBytes((int) file.Length), true)) {
            Object.Destroy(texture);
            return null;
        }

        var cell = texture.width / 2;
        Add(CourierHat.Meituan, right ? 383 : 258, 509, 382f);
        Add(CourierHat.Eleme, right ? 398 : 196, 502, 371f);
        Add(CourierHat.JD, right ? 360 : 290, 483, 370f);
        Add(CourierHat.SF, right ? 352 : 231, 475, 405f);
        return Hats[side, index];

        void Add(CourierHat style, int x, int y, float density) {
            var slot = (int) style - 1;
            var rect = new Rect((slot % 2) * cell, (1 - slot / 2) * cell, cell, cell);
            var pivot = new Vector2((float) x / cell, 1f - (float) y / cell);
            Hats[side, slot] = Sprite.Create(texture, rect, pivot, density, 0, SpriteMeshType.FullRect);
        }
    }

    internal static void Draw(ref SpriteRenderer? hat, CourierHat style, MeshRenderer body, tk2dSprite sprite,
        List<Vector3> vertices, Color tint) {
        var definitions = sprite.Collection.spriteDefinitions;
        var id = sprite.spriteId;
        if ((uint) id >= definitions.Length || definitions[id] is not { } frame || vertices.Count == 0) return;
        var min = vertices[0];
        var max = min;
        foreach (var point in vertices) {
            min = Vector3.Min(min, point);
            max = Vector3.Max(max, point);
        }
        var scale = sprite.scale;
        if (scale.x == 0f || scale.y == 0f) return;
        var w = Mathf.RoundToInt(Mathf.Abs((max.x - min.x) * 64f / scale.x));
        var h = Mathf.RoundToInt(Mathf.Abs((max.y - min.y) * 64f / scale.y));
        if (!Anchors.TryGetValue((frame.name, w, h), out var anchor)) return;

        var eyes = new Vector3((scale.x > 0 ? min.x : max.x) + anchor.X * scale.x / 64f,
            (scale.y > 0 ? min.y : max.y) + anchor.Y * scale.y / 64f, min.z - .01f);
        var rotation = anchor.Angle - (anchor.Right ? 132f : 48f);
        if (scale.x * scale.y < 0) rotation = -rotation;
        if (hat == null) {
            var child = new GameObject("SSMP Hat");
            child.transform.SetParent(body.transform, false);
            hat = child.AddComponent<SpriteRenderer>();
        }
        hat.gameObject.layer = body.gameObject.layer;
        hat.sortingLayerID = body.sortingLayerID;
        hat.sortingOrder = body.sortingOrder + 1;
        hat.color = tint;
        hat.transform.localPosition = eyes;
        hat.transform.localRotation = Quaternion.Euler(0f, 0f, rotation);
        Wear(hat, style, anchor.Right ? scale.x : -scale.x, scale.y);
    }

    internal static void Wear(SpriteRenderer hat, CourierHat style, float facing, float height) {
        var mirrored = hat.transform.parent.localToWorldMatrix.determinant < 0f;
        var right = (facing > 0f) != mirrored;
        hat.transform.localScale = new Vector3(right ? facing : -facing, height, 1f);
        hat.sprite = style == CourierHat.None ? null : Art(style, right);
        hat.enabled = hat.sprite != null;
    }
}
