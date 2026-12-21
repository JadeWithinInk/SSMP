using System;
using System.IO;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Skin;

internal static class CloakShader {
    private static Material? _material;
    private static bool _failed;
    private static readonly int Region = Shader.PropertyToID("_Region");
    private static readonly int Main = Shader.PropertyToID("_Main");
    private static readonly int Shadow = Shader.PropertyToID("_Shadow");
    private static readonly int Light = Shader.PropertyToID("_Light");
    private static readonly int Linear = Shader.PropertyToID("_Linear");
    private static readonly int Trim = Shader.PropertyToID("_Trim");
    private static readonly int Down = Shader.PropertyToID("_Down");

    private static Material Load() {
        using var source = typeof(CloakShader).Assembly.GetManifestResourceStream("SSMP.Cloak")!;
        using var reader = new BinaryReader(source);
        var bundle = AssetBundle.LoadFromMemory(reader.ReadBytes((int) source.Length));
        if (bundle == null) {
            throw new InvalidDataException("Failed to load cloak bundle");
        }

        try {
            var shader = bundle.LoadAsset<Shader>("Assets/CloakTile.shader");
            if (shader == null || !shader.isSupported) {
                throw new InvalidOperationException("Unsupported cloak shader");
            }

            return new Material(shader) { name = "SSMP cloak", hideFlags = HideFlags.HideAndDontSave };
        } finally {
            bundle.Unload(false);
        }
    }

    public static bool Draw(Texture atlas, RenderTexture target, Vector4 region, int rgb, CourierHat hat, Vector2 down) {
        if (_failed) {
            return false;
        }

        var active = RenderTexture.active;
        var write = GL.sRGBWrite;
        try {
            if (_material == null) {
                _material = Load();
            }

            var palette = CloakPalette.For(rgb);
            var linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            _material.SetVector(Region, region);
            _material.SetFloat(Linear, linear ? 1 : 0);
            _material.SetVector(Main, Channels(palette.Main));
            _material.SetVector(Shadow, Channels(palette.Shadow));
            _material.SetVector(Light, Channels(palette.Light));
            _material.SetVector(Trim, hat == CourierHat.None ? Vector4.zero : Channels(hat.TrimRgb()));
            _material.SetVector(Down, new Vector4(down.x / atlas.width, down.y / atlas.height,
                hat == CourierHat.None ? 0 : 1, hat == CourierHat.SF ? 1 : 0));
            GL.sRGBWrite = linear;
            Graphics.Blit(atlas, target, _material, 0);
            return true;
        } catch (Exception error) {
            _failed = true;
            Logger.Warn($"Keeping original cloak colours: {error.Message}");
            return false;
        } finally {
            GL.sRGBWrite = write;
            RenderTexture.active = active;
        }

        static Vector4 Channels(int colour) => new(colour >> 16, (colour >> 8) & 255, colour & 255, 0);
    }
}
