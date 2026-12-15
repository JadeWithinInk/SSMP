using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildCloak {
    public static void Build() {
        var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Bundle"));
        Directory.CreateDirectory(path);
        var job = new AssetBundleBuild {
            assetBundleName = "cloak.bundle",
            assetNames = new[] { "Assets/CloakTile.shader" }
        };
        var built = BuildPipeline.BuildAssetBundles(path, new[] { job },
            BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.ChunkBasedCompression,
            BuildTarget.StandaloneWindows64);
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(job.assetNames[0]);
        if (built == null || shader == null || ShaderUtil.ShaderHasError(shader)) {
            throw new InvalidOperationException("Failed to compile SSMP's cloak shader");
        }
    }
}
