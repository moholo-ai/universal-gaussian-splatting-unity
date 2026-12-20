[Documentation](README.md) / Plugin API

# Build a format plugin for Unity

**New to the API?** Follow the [Beads tutorial](FORMAT-TUTORIAL.md) for a working parser, an input file, a Unity capture and failure tests. For playback of an existing file, start with the [C# player](RUNTIME.md).

[Register a plugin](#public-api) · [Frame layout](#frame-layout) · [Storage](#storage-and-network-access) · [Stripped builds](#keep-callbacks-in-stripped-players) · [Position streaming on main](#streaming-positions)

Plugin API 1 is included in the base package from 1.0.0-pre.2. A format plugin is a separate Unity Package Manager package. It can be public or private. The core has no dependency on the plugin.

## Try the sample

1. Install the [base package](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/README.md) first. Keep it in the project's direct dependencies.
2. Install the Orbit Dots example from this checkout with **Install package from disk**. Select the following file. Use example version 1.0.0-pre.3 or later for stripped players. Install the matching base package, version 1.0.0-pre.3.

```text
Plugins/co.moholo.splats.example/package.json
```

3. Create a plain text file called `Assets/demo.orbitdots` containing `ORBIT 512`. Drag the asset into a scene, put your camera at (0, 0, -5) facing positive Z and press Play. You should see a colored animated ring.
4. Expand **Diagnostics** on the splat component to check the plugin ID and version. The file picker now lists the extension. Remove the example in Package Manager to uninstall it.

## Create a package

From a clone of this repository, run the following with Python 3.9 or newer. Use a package ID and extension you control. Keep your output outside this repository.

```sh
python3 tools/new_plugin.py com.example.clouds cloudpts ../my-plugins
```

This creates `../my-plugins/com.example.clouds` with its own manifest, assembly names, Unity GUIDs, importer and working animation. Install its package.json from disk, then try `CLOUDPTS 512` in a .cloudpts file. Replace the example parser and source with your own code. Preserve the MIT copyright and permission notice for any template code you retain.

## Public API

- Implement `ISplatPlugin` with a unique ID and format name, a package version, a literal API major of 1, and extensions such as `.cloudpts`. An empty extension array works for signature-only detection. Keep metadata immutable. The same ID and type can register repeatedly. Conflicting IDs, duplicate names and incompatible versions are rejected.
- Call `SplatPlugins.Register` from editor and player initialization callbacks as shown in [DotsPlugin.cs](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/Plugins/co.moholo.splats.example/Runtime/DotsPlugin.cs). Keep the runtime assembly marker described below. Install only trusted Unity packages. Registration runs installed code and never downloads code.
- `Probe` inspects up to the supplied length, at most 4096 bytes. Return 0 for unknown data, a lower score for an extension hint and 100 for a strong signature. The highest score wins and later registrations win ties. Validate input again in `Load`, including when a loader is forced by name.
- `Load` receives `ISplatStorage` and `SplatLoadOptions`. Honor the count and SH limits. Return a new `IGaussianSource` per open. Set frame count and rate for animation. Implement `IFrameAddressable` only when independent frames can be decoded concurrently. Keep Unity object access on the main thread. Dispose resources when the player closes the source.
- Use `ISplatFile` for disk paths, `ISplatStreamStorage` for seekable data and `ISplatStorage.Read` for relative companion files. Self-contained files can reuse [the example importer](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/Plugins/co.moholo.splats.example/Editor/DotsImporter.cs). Unity requires a ScriptedImporter attribute for each extension in the Project window. Multi-file or very large sources should open through the component's Source path or URL.
- HTTP(S) files download before normal detection by default. For streaming, implement `ISplatUrlPlugin` too. Match only your own URLs in `HandlesUrl`. It runs synchronously, so avoid I/O. `OpenUrl` receives the original URL and options on the load worker. Return false from `HandlesUrl` on targets without the threading or network support you require.
- `SplatPlugins.Installed` returns a snapshot. `Unregister(id)` removes future opens including URL routes. Existing sources keep their lifetime. Unity assembly reload clears static registrations. Legacy `ISplatLoader` registrations still work.

## Frame layout

The [Beads exercise](FORMAT-TUTORIAL.md) shows a complete `Load` method. The following contract also applies to a source created directly in code.

Create `new GaussianFrame(count, degree)`. Use one consistent point order across all arrays. Let `i` be the point index, `c` the color or axis index in 0–2 and `k` a zero-based higher-order coefficient index. The [frame implementation](../Runtime/Core/GaussianFrame.cs) defines the layout.

| Array | Index | Values expected by the renderer |
| --- | --- | --- |
| `Positions` | `3*i + c` | XYZ in your scene units. X right, Y down, Z forward. Apply coordinate conversion once. |
| `Scales` | `3*i + c` | Three positive linear scales. Exponentiate log scales once when decoding a file that uses them. |
| `Rotations` | `4*i` through `4*i+3` | Normalized quaternion XYZW. Identity is (0, 0, 0, 1). |
| `Opacities` | `i` | Linear opacity in [0, 1]. Convert logits when the format stores logits. |
| `ShDc` | `3*i + c` | Base SH coefficients. For normalized display RGB use `(channel - 0.5f) / GaussianFrame.ShC0`. |
| `ShRest` | `(i * m + k) * 3 + c` | Higher-order coefficients with RGB adjacent, where `m = (degree + 1)² - 1`. Degree zero has no higher array. |

For example, a degree-1 point stores three extra basis coefficients, each with three channels. A degree-3 point stores 15 extra coefficients and 45 floats. Some exporters store all red coefficients together. Transpose those on input and verify a rotating view with a known reference.

### Implement an animated source

- For a still, return `new StaticGaussianSource(frame, Name)`. For a clip, implement `IGaussianSource`. Set `Info.Format`, `MaxCount`, `FrameCount`, `FrameRate` and `ShDegree`. `Duration` is the frame count divided by the positive source rate.
- `OpenFrame(double seconds)` returns data valid until the next call or disposal. For regular discrete frames, floor the time multiplied by the source rate, then clamp the index to the valid range. A clip with 120 poses at 30 FPS ends on index 119.
- Implement `IFrameAddressable.DecodeFrame(int index)` when any frame can be decoded independently, in parallel and out of order. Avoid a shared seek cursor and mutable scratch arrays. If an algorithm depends on previous poses, keep the sequential interface until random access is safe.
- Expect early close, a second open or a seek while work is in flight. Release owned streams and caches in `Dispose`. Keep decoder work independent of Unity scene objects. A runtime with no background threads can execute loading inline.

Check a new decoder with a known first pose, middle pose, final pose, backward seek and repeated opens. Compare attribute arrays as well as counts. A visually plausible rotation can still have its quaternion components in the wrong order.

## Storage and network access

| Capability | Use it for | Boundary |
| --- | --- | --- |
| `ISplatStorage` | `MainName`, `ReadMain()`, `Exists(relativeName)` and `Read(relativeName)` | Resolve companion names relative to the main file. Keep them inside the intended data root. |
| `ISplatStreamStorage` | `MainLength` and `OpenMain()` | Check size before allocation. Dispose each stream you open. |
| `ISplatFile` | `FullPath` for a local file | A memory asset or browser download may have no filesystem path. |
| `ISplatDirectory` | `OpenedAsFolder` and `ListFiles()` | A URL does not provide a directory listing by default. |
| `MemorySplatStorage` | Assemble a manifest and its neighboring files from known bytes | Add each entry before opening. Keep the arrays immutable. |

The built-in sequence reader is a useful way to test a storage adapter. This helper supplies two complete, self-contained SPLAT files and a manifest. Use `player.Open(TwoPoses.Create(first.Data, second.Data))` with two imported SPLAT assets. If you inspect the result without a player, dispose it yourself.

```csharp
using System.Text;
using Moholo.UniversalGaussianSplatting;

public static class TwoPoses
{
    public static IGaussianSource Create(byte[] first, byte[] second)
    {
        const string json = "{\"splatSequence\":1,\"fps\":2,\"files\":[\"a.splat\",\"b.splat\"]}";
        var storage = new MemorySplatStorage("clip.json", Encoding.UTF8.GetBytes(json))
            .Add("a.splat", first)
            .Add("b.splat", second);
        return SplatLoaderRegistry.Open(storage);
    }
}
```

For a URL plugin, `HandlesUrl` runs during routing and must be fast. Match a specific scheme, host and path pattern that you own. Return false for unrelated URLs so the regular downloader and other plugins still work. `OpenUrl` receives the original string and loader limits. Keep network timeouts, request sizes and cache ownership explicit. Never place credentials in diagnostics. Test failed, partial and canceled requests as well as the working path.

### Registration and isolation

The Editor importer, player startup and runtime loader do different jobs. Test each independently.

| Check | What it establishes |
| --- | --- |
| Import, then force a reimport | The Editor assembly owns the suffix and calls the shared importer. |
| Inspect `SplatPlugins.Installed` after two registrations | The ID appears once. Names must be unique even across plugins with different IDs. |
| Rename a memory input and keep its signature | Detection works independently of Unity's importer. Headerless formats may need the correct suffix. |
| Pass invalid bytes with `ForceLoader` set to the format name | `Load` validates even when automatic probing is skipped. |
| Call `SplatPlugins.Unregister(id)` with a source still open | New requests stop routing to the plugin. The caller can finish using and dispose the existing source. |
| Repeat Play Mode with domain reload disabled | The startup callback restores registration without duplicates. |
| Build with only base types referenced by scene scripts | The plugin survives managed stripping on the target. |

[Registry](../Runtime/Core/SplatLoaderRegistry.cs) · [Plugin contracts](../Runtime/Core/SplatPlugins.cs) · [Storage contracts](../Runtime/Core/SplatStorage.cs)

## Streaming positions

The development branch supports `IPositionOnlySource` for animation with a fixed number and order of Gaussians. A source can keep scales, rotations, opacity and shading coefficients on the GPU while uploading new centers every frame. Use the development checkout for this API. The pre.3 download predates it.

Keep **all arrays immutable** for the lifetime of the source. Each pose needs three floats per Gaussian, in source order. Reusing the same position array means reusing the same pose, including its bounds. The following example takes a decoded reference frame and an array of poses.

```csharp
using System;
using Moholo.UniversalGaussianSplatting;

public sealed class PositionClip : IPositionOnlySource
{
    readonly GaussianFrame basis;
    readonly float[][] poses;
    public GaussianSourceInfo Info { get; }

    public PositionClip(GaussianFrame basis, float[][] poses, double fps)
    {
        if (basis == null || poses == null || poses.Length < 2 ||
            !(fps > 0) || double.IsInfinity(fps)) throw new ArgumentException();
        this.basis = basis;
        this.poses = poses;
        Info = new GaussianSourceInfo {
            Format = "Position clip", FrameCount = poses.Length, FrameRate = fps,
            MaxCount = basis.Count, ShDegree = basis.ShDegree
        };
    }

    public GaussianFrame DecodeFrame(int index) => basis.WithPositions(poses[index]);
    public GaussianFrame OpenFrame(double seconds) =>
        DecodeFrame((int)Math.Min(poses.Length - 1, Math.Max(0, seconds * Info.FrameRate)));
    public void Dispose() { }
}
```

Open the clip with `player.Open(new PositionClip(basis, poses, 60))`. The player uploads the full first frame. It uses full uploads on devices without the required compute support, when attributes change array identity, when a deformer runs or a mask removes points, and for per-Gaussian SH degrees. For changing colors, rotations, opacity or topology, use a regular `IGaussianSource` with complete frames.

## Keep callbacks in stripped players

A scene can use an imported asset without referencing the plugin assembly directly. Unity may then omit the assembly when building a player. The Editor will still recognize the file. The original 1.0.0-pre.2 example had this issue on WebGL.

For plugins generated from the original example, put this attribute once in the **runtime** assembly after the using directives and before the namespace. The updated generator includes it.

```csharp
#if UNITY_5_3_OR_NEWER
[assembly: UnityEngine.Scripting.AlwaysLinkAssembly]
#endif
```

Keep the `RuntimeInitializeOnLoadMethod` on the registration method. [AlwaysLinkAssembly](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Scripting.AlwaysLinkAssemblyAttribute.html) tells UnityLinker to process the assembly. Preserve any additional types reached only by reflection separately.

Test a stripped player whose scripts use only the base API. Check that the plugin appears exactly once in `SplatPlugins.Installed`, then open and seek its animated sample. Calling the plugin from the test directly can mask a missing startup callback.

## Release independently

Keep the core as a versioned dependency in the plugin manifest. Pin both packages in the project's manifest for Git or tarball installs, since Unity does not resolve arbitrary Git dependencies from a package's own manifest. Publish only the plugin package from its own repository or registry. Verify import, standalone player builds, startup with domain reload disabled, repeated opens, disposal and plugin removal on each supported target. No change to the core repository is required.

## Compatibility check

The [tutorial example](FORMAT-TUTORIAL.md) was tested with the released base package and Orbit Dots in Unity 6000.3.8f1 on Windows with Direct3D 11 and High managed stripping. The same player loaded the Quick Start knot, played and scrubbed the ring, unloaded it and rendered the 14-point Beads file. See the [repeatable host checks](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/tests/docs/tutorial.py) for the reader and the [build checklist](DEPLOYMENT.md) for device verification.

We built a Unity 6000.3.8f1 WebGL player with the base package, Orbit Dots and a generated CLOUDPTS plugin. The test imported and rendered both formats, removed Orbit Dots at runtime and verified that CLOUDPTS still rendered and advanced to a different pose. The player passed all 31 checks. A separate build with just the example extension passed 26 checks.
