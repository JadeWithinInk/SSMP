# Cloak shader

The client reads the original sprite atlas at runtime and draws just the current frame into a reusable tile. The shader estimates cloth coverage from the original red ramp. Its three targets come from `CloakPalette`. The original red skips this pass.

To regenerate the Windows asset with Unity 6000.0.61f1, create an empty project, place [CloakTile.shader](CloakTile.shader) in `Assets` and [BuildCloak.cs](BuildCloak.cs) in `Assets/Editor`. Run the editor in batch mode.

```powershell
& $unityEditor -batchmode -quit -nographics -projectPath $project -executeMethod BuildCloak.Build
```

Copy `Bundle/cloak.bundle` from the parent directory of the project to `SSMP/Resource/Cloak`. The normal .NET build embeds the checked-in bundle and requires no Unity installation.
