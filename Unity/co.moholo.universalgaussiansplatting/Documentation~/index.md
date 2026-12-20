# Moholo Universal Splatting

Copyright (c) 2026 Moholo Inc. Distributed under the MIT License.

This preview targets Unity 6, the built-in render pipeline, URP and HDRP.
It uses the built-in IMGUI and UnityWebRequest modules. Test your target device and pipeline with the camera path and data you intend to ship.

## Getting started

[Illustrated tutorial](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/TUTORIAL.md) · [Data and sequences](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/SOURCES.md) · [Runtime examples](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/RUNTIME.md) · [Build checklist](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/DEPLOYMENT.md) · [Troubleshooting](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/TROUBLESHOOTING.md)

The guides identify which features require a development checkout. The pre.3 release includes the base player and plugin API 1.

1. Drag the **Universal Gaussian Splatting** prefab (`Prefabs/Universal Gaussian Splatting.prefab` in the package, or GameObject > Moholo >
   Universal Gaussian Splatting) into your scene and assign a splat asset or a **Source**. Your camera, your controls: the
   package never creates, moves or configures a camera; it only reads the cameras that render, to sort and stream.
2. Package Manager > Moholo Universal Splatting > Samples > **Quick Start** > Import: the prefab with the small
   `knot.splat` assigned. Drag `Assets/Samples/Moholo Universal Splatting/<version>/Quick Start/Universal Gaussian Splatting (knot).prefab`
   into any scene that has a camera and press Play.
3. For your own files: drag a splat file into the Project window and the imported asset into a scene or click **Add to Active Scene** in its inspector. You can also add
   **Universal Gaussian Splatting** (Add Component > Moholo) and set **Source** to a file path,
   a `StreamingAssets`-relative path or an `http(s)` URL.

The **Custom Format Module** sample is a complete format module in one file (see "Adding a format").

## Components

### Universal Gaussian Splatting
The one component: opens a source, plays it, and draws it. Add Component > Moholo > Universal Gaussian Splatting.

| Member | Meaning |
|---|---|
| `asset` | An imported splat asset. Wins over `source`. |
| `source` | File path, `StreamingAssets`-relative path, or `http(s)` URL. |
| `Open(string)`, `Open(GaussianSplatAsset)`, `Open(name, bytes)`, `Open(IGaussianSource)` | Open a source. Decoding uses a worker where supported. A WebGL player can decode inline. |
| `Play()`, `Pause()`, `Stop()`, `Seek(seconds)` | Transport for animated sources (sequences). |
| `Close()` | Frees the source and the GPU data. |
| `Status` | `Idle`, `Loading`, `Ready`, `Playing`, `Paused`, `Error`. |
| `Error` | What is wrong with the file, written for the person who opened it. |
| `Info` | Format, frame count and rate, SH degree, notes from the loader. |
| `Count`, `Frame`, `Time`, `Bytes`, `LoadMilliseconds` | Live numbers. |
| `onOpened`, `onError`, `onStatusChanged` | Events. |
| `loadEffect`, `loadEffectSeconds` | How a scene appears once loaded: `None`, `Fade`, `Grow`, `RevealFromCamera`, `RevealFromCentre`. `StartLoadEffect()` plays it again. |
| `lodDistances` | Authored level-of-detail distances for a streamed scene, ascending, in the scene's units (empty = the file's own). A fixed author setting; every gaussian of the chosen levels is drawn. `StreamProgress` reports how much of the view is loaded. (`maxGaussians` is kept for compatibility and has no effect.) |
| `viewCamera` | The camera whose position decides what a streamed scene loads (empty = main camera). |

### Splat Mask

Masks out part of a scene or clip. Add one with **GameObject > Moholo > Splat Mask** (with the splat object selected it becomes
its child, placed around its gaussians) or with **Add Mask** in the player's Masks group.

- **Shape**: Box, Ellipsoid, Cylinder, or Convex. The first three are unit shapes placed by the mask object's own transform:
  move, rotate and scale it with the usual Scene view tools, or drag the dot on a face to move that side only.
  Convex is the body around a set of keys: drag a key in the Scene view, click a blue dot on an edge to add a key there,
  Ctrl-click a key to delete it. The body is convex: a key dragged inside it changes nothing. At most 14 keys.
- **Mode**: Keep Inside draws only what is inside the shape; Remove Inside cuts the shape out.
- **Feather**: a soft edge. Gaussians fade in from the surface inwards over this share of the way to the centre.
- **Targets**: the renderers the mask acts on. Empty: the renderer the mask is a child of; a mask outside any renderer
  acts on all of them. A renderer takes up to 4 masks; their effects combine.

Everything can be animated (the transform, the feather, the shape, the keys) from the Animation window, Timeline or code.

How early masked gaussians are discarded:

- When drawing, every gaussian is tested against the masks before any other work on it (colour, projection, sorting key).
  This is always on and follows a moving mask exactly.
- Clips (player, **Mask Discard**, on by default): while the masks stand still, each decoded frame drops the gaussians the
  masks remove before it is packed, uploaded and sorted. When a mask moves, this stops at once and resumes when it rests.
- Still scenes (player, **Bake Masks At Load**, off by default): the gaussians the masks remove are left out when the scene
  is loaded. Use it for masks that do not move afterwards.
- **Save Masked Copy...** (player, Masks group; still scenes): writes a PLY file without the masked gaussians, the soft
  edges worked into the opacities, and offers to use it as the source. From code: `SaveMaskedCopy(path)`.

### Rendering settings
The component draws through the **Universal Gaussian Renderer** (`UniversalGaussianRenderer`, formerly
`GaussianSplatRenderer`), which it adds itself and keeps out of the inspector; its settings appear in the component's
**Appearance** and performance groups (**Sorting**, **View Pass & Culling**, **Drawing**, **Web Builds**) and are reached from code as `Renderer`. A renderer used on its own (Add
Component > Moholo > Universal Gaussian Renderer, fed from code) has an inspector with the same groups.

The inspector starts with a status line (state, format, gaussians, SH degree, load time, active sort path) and groups the
settings as Source, Playback, Appearance, Sorting, View Pass & Culling, Drawing, Web Builds, Loading & Streaming, XR, Events and Diagnostics; each group
remembers whether it is open. **Source** is either an imported asset or one path / URL field (the "..." button picks a
file). The Appearance setting under *Changes the image* (`maxExtentSigma`) draws fewer pixels of each splat for speed and is
marked when on. No setting draws fewer gaussians: every gaussian the data holds is drawn; a pixel whose opacity is under
1/255 is left out.

Scenes and prefabs from before the rename keep working: the renderer's script keeps its GUID, so the component and
its settings are kept. Scripts that name `GaussianSplatRenderer` need the new name, `UniversalGaussianRenderer`
(the type carries `[MovedFrom]`, but Unity's API updater does not apply it to a package compiled from source).

| Setting | Meaning |
|---|---|
| `splatScale`, `opacityScale` | Global multipliers. |
| `maxShDegree` | 0 = flat colour (fastest), 3 = full view-dependent colour. |
| `antialiasing` | `Auto` follows the file; `On` fades gaussians smaller than a pixel instead of thickening them (fewer fragments at a distance); `Off` is the classic look. |
| `flipY` | Most captures are stored Y-down; on by default. |
| `threadedSort`, `sortBits` | Sort on worker threads; depth bins as a power of two. |
| `CoreBounds` | Bounds of the bulk of the scene - use it to place a camera. |

### Transparent surfaces

**Development checkout.** This setting was added after 1.0.0-pre.3.

Open **Drawing → Transparency Surfaces** and add the transforms of the transparent meshes, particle systems or world-space UI rectangles that intersect your splats. Leave the list empty for normal rendering. In code, assign the same transforms on the renderer.

```csharp
player.Renderer.transparencySurfaces = new Transform[] { glass, labelRect };
```

For one pane use its normal transparent material at queue 3000. For overlapping panes, set the far pane to 3000 and the near pane to 3010. Order the queues from back to front. The order of transforms in the list does not matter. The renderer supports up to four different queues in 2502–3999, with at least one free queue between them. Invalid queue combinations fall back to normal sorting.

Each selected queue contributes one visible surface depth per pixel. UGS draws the parts of each projected Gaussian behind and in front of that surface in separate passes. Overlapping surfaces at the same queue share the nearest depth. If the order of two panes changes with the camera, their queues must change too. Use ordinary transparent sorting settings on the selected objects. Opaque scene depth still applies.

- Meshes use their geometry. Skinned meshes and particle systems require a snapshot each frame. Particle trails, custom vertex displacement, refraction and shader-defined depth are outside this mode.
- Use a RectTransform on a world-space canvas for labels and panels. Screen Space Overlay stays with Unity's UI system.
- Active surfaces force direct drawing and take precedence over Render Queue Offset. Each additional queue adds another splat draw and a depth texture region per eye. This requires a single-channel float render target. Measure on your target device before enabling it in a large scene.

### Performance options and platform defaults
Start with Auto when an option offers it. The Inspector estimates the choice for the active build target. The player resolves the choice for the device and graphics API that actually run. Component overrides take precedence over global test overrides and platform defaults. Use the active sort and view-pass diagnostics to confirm a particular scene.

| Setting | Default behavior and when to inspect it |
| --- | --- |
| `sortMode` | GPU radix on supported desktop Direct3D, Vulkan, Metal and WebGPU configurations with compute support. CPU counting sort on OpenGL, WebGL 2 and most mobile devices. On supported iOS Metal devices outside XR the GPU path becomes eligible at 1.5 million points. |
| `radixPasses`, `radixBlockSize` | Tiled radix by default. Use PerBlock to compare block sizes with a controlled camera path. |
| `viewPass`, `viewPassMinGaussians` | The graphics API, cluster mode and SH workload can affect eligibility. The thresholds below are starting values. Check `ViewPassActive` after rendering. |
| `target` | Mobile prefers an offscreen layer where supported. Pipeline, stereo and active transparency surfaces can require direct drawing. |
| `indexedQuads` | Enabled by default on Direct3D 11, Metal and browsers. |
| `sortThreads` | One fewer than the logical core count, clamped to 1–12. One in a browser. |
| `readAhead` | Two fewer than the logical core count, clamped to 2–8. One in a browser. Measure peak memory as well as frame time. |
| `slicedSortBudgetMs` | 3 ms per frame for sliced sorting on targets without threads. |
| `resortOnMove`, `webDirectUpload` | Enabled by default. |

[Rendering and profiling guide](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/RENDERING.md) · [Measured device results](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/BENCHMARKS.md)

**Platform defaults for an eight-core device**

| Platform | Sort | Radix passes | View pass from | Target | Indexed quads | Sort threads | Read-ahead |
|---|---|---|---|---|---|---|---|
| Windows, Direct3D 11, NVIDIA | GPU radix | tiled | 2,500,000 | direct | on | 7 | 6 |
| Windows, Direct3D 11, other GPU | GPU radix | tiled | 0 | direct | on | 7 | 6 |
| Windows, Direct3D 12, NVIDIA | GPU radix | tiled | 2,500,000 | direct | off | 7 | 6 |
| Windows, Vulkan, NVIDIA | GPU radix | tiled | 2,500,000 | direct | off | 7 | 6 |
| Windows, Vulkan, other GPU | GPU radix | tiled | 0 | direct | off | 7 | 6 |
| Windows PC VR, Direct3D 11, NVIDIA | GPU radix | tiled | 0 | direct | on | 7 | 6 |
| macOS, Metal | GPU radix | tiled | 0 | direct | on | 7 | 6 |
| Linux, Vulkan, NVIDIA | GPU radix | tiled | 2,500,000 | direct | off | 7 | 6 |
| Linux, OpenGL core | CPU | tiled | n/a | direct | off | 7 | 6 |
| iOS, Metal | CPU, GPU radix from 1,500,000 | tiled | 0 | off-screen | on | 7 | 6 |
| Android phone, Vulkan | CPU | tiled | 0 | off-screen | off | 7 | 6 |
| Android phone, OpenGL ES 3 | CPU | tiled | n/a | off-screen | off | 7 | 6 |
| Quest / Android XR, Vulkan | CPU | tiled | 0 | off-screen | off | 7 | 6 |
| visionOS, Metal | CPU | tiled | 0 | off-screen | on | 7 | 6 |
| Browser, WebGL2 | CPU | tiled | n/a | direct | on | 1 | 1 |
| Browser, WebGPU | GPU radix | tiled | no SH: 1,500,000; SH: never | direct | on | 1 | 1 |

In the editor the inspector shows under each option on Auto what it resolves to for the **active build target**
("Auto: CPU counting sort on worker threads on Android / Vulkan"), and follows a platform switch. A player build logs the
target's defaults (`SPLAT_DEFAULTS build ...`), lists each renderer in the built scenes with its Auto options, and bakes
the target's device class (`Resources/MoholoSplatBuildDefaults`, removed after the build): the player fills from it what
its own device check cannot tell (for example an Android build for a headset). Options set explicitly are never changed.
At run time `UniversalGaussianRenderer.PlatformDefaults` and `SplatDeviceInfo.Current` report what the device resolved.

### Splat Quality Governor (optional, off by default)

An optional component that trades quality for frame rate. **It is off by default**: the package never adds it, and without
it the plugin draws at full quality whatever the frame rate. It runs only in a scene where it has been added with
Add Component > Moholo > Splat Quality Governor (optional) and is enabled. Measure your own content before you turn it on.

What it lowers, and nothing else, in this order:

1. **View-dependent colour**: the spherical-harmonic bands are switched off and every gaussian keeps its base colour
   (`colourStep`).
2. **Render resolution**: the eye buffers' viewport in XR (no buffer is reallocated), the engine's dynamic resolution
   elsewhere (cameras with Allow Dynamic Resolution, on graphics APIs that have it), in the steps of `renderScales`
   (0.9, 0.8, 0.7, 0.6, 0.5 of the full resolution by default).

**It never cuts gaussians.** No step removes, culls, caps or coarsens a gaussian: every gaussian the source holds is drawn
at every step, and the gaussian count, the level-of-detail choice and the sort are never touched.

When the frame rate falls below the target it takes one step down; while the rate holds it climbs back one step at a time,
and turning the component off restores full quality at once. The target is `targetRate`, or when that is 0 the headset's
refresh rate in XR, else the application's target frame rate, else the display's rate. Outside XR it may climb back by
trying a step up (`climbByTrying`); in XR it climbs back only on measured headroom, so it needs Player Settings > Other
Settings > Frame Timing Stats: without frame timings it gives quality up in a headset but never takes it back (it logs a
warning once). `State` says what is given up now (for example `colour 1/1, resolution 2/5`), `logChanges` logs every change.

It helps when rendering is what holds the frame rate back. When decoding a clip is the limit, lowering colour and
resolution does not raise the frame rate and only costs quality; check that first with the playback counters.

Code can add steps after the two above with `SplatQualityGovernor.AddStep` (`ISplatQualityStep`, or a name, a number of
levels and a function); `order` places them (colour 100, resolution 200). Such a step may lower how gaussians are shaded or
shown, never how many are drawn: it must not remove, cull, cap or coarsen gaussians or change a budget or level-of-detail
setting. The decisions are in `SplatQualityLadder`, which can be tested with made-up frame times (no rendering).

### Browsers: WebGPU (experimental) and WebGL2

A Unity browser build runs on WebGL2 (no compute shaders: CPU sort in a web worker, vertex-stage draw) or on WebGPU
(compute shaders: the GPU radix sort, the view pass and cluster culling, the same paths as desktop Direct3D, Vulkan and
Metal). To get WebGPU, put **WebGPU** first in Player Settings > WebGL > Other Settings > Graphics APIs and keep
**WebGL 2** after it: a browser that offers WebGPU runs the WebGPU path, any other browser the WebGL2 path of the same
build (the API is read from the running device, so the defaults follow it). WebGPU in Unity is marked experimental
(Unity 6000.3: no project setting is needed to list it).

Start with WebGL2 and measure performance on your target browsers before enabling WebGPU. Streamed SOG requires background threads and is unavailable in the web player.

## Importer compatibility

If a second package already claims an extension, set `MOHOLO_OPTIONAL_IMPORTERS`
in Player Settings under Scripting Define Symbols for each build target you use.
Select **Gaussian Splat Importer** on each file to open with this package, including
the Quick Start sample. You can also bypass the importer by setting **Source**.

## Formats

| Format | Extensions | Notes |
|---|---|---|
| 3DGS PLY | `.ply` | Binary and ASCII, SH 0-3. Plain point clouds open as small dots. |
| Compressed PLY | `.compressed.ply` | |
| .splat | `.splat` | Flat colour. |
| SPLATV | `.splatv` | Experimental animated clips with a two-second playback cycle. |
| .ksplat | `.ksplat` | Compression levels 0-2. |
| SPZ | `.spz` | Versions 1-4. |
| SOG | `.sog`, folder with `meta.json` | Versions 1-3, lossless WebP. |
| glTF | `.glb`, `.gltf` | `KHR_gaussian_splatting`. |
| OpenUSD | `.usda`, `.usdc`, `.usd`, `.usdz` | `ParticleField3DGaussianSplat`. |
| Sequence | folder of numbered files, `.json` manifest | Any still format, one file per frame. |

`.glb`, `.gltf` and USD files keep their usual importer in the Project window; choose
*Gaussian Splat Importer* in the importer drop-down of the file, or open them by path.

A local sequence manifest resolves frames beside the JSON file. A normal URL download supplies only one file. For an embedded sequence provide all the frames through a storage adapter.

```json
{ "splatSequence": 1, "fps": 30, "pattern": "frame_{0:0000}.ply", "start": 1, "count": 120 }
```

## Adding a format

Start with the [reader tutorial](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/FORMAT-TUTORIAL.md). Use [plugin API 1](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/PLUGINS.md) for an independently installed package. The Diagnostics group lists registered plugins and API versions.

Implement `ISplatPlugin` and register with `SplatPlugins.Register` at Editor and player startup. Return an `IGaussianSource` from the loader. Existing `ISplatLoader` modules can continue using `SplatLoaderRegistry.Register`.
`IGaussianDeformer` is the hook for modules that move gaussians between source and renderer.

## Colour

Splat colours are display-referred. In a Gamma project the result equals the reference
rasteriser. In a Linear project colours are converted to linear light before blending, which is
what the rest of a linear scene expects; semi-transparent overlaps differ slightly from the Gamma result.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| "is not a gaussian-splat format this player knows" | The file is another kind of file, or a format not in the table. |
| "file truncated" | The download or copy is incomplete. |
| Upside down | Toggle **Flip Y** on the renderer, or rotate the GameObject. |
| Slow when the whole scene is small on screen | Set **Antialiasing** to **On**. |
| Lower SH degree than the file has | The device's largest texture cannot hold the SH data; the inspector says so. |
| Nothing in a build | The package's `Runtime/Resources` folder holds the shader; do not exclude it. |
| URL stream does not play in edit mode | In edit mode a URL loads and shows its first frame in the scene; it plays in play mode. Unity 6 blocks plain http:// unless Player Settings > Allow downloads over HTTP allows it: use https. |
| Another package already imports the same file type | Add `MOHOLO_OPTIONAL_IMPORTERS` to the active build target’s scripting define symbols and choose **Gaussian Splat Importer** per file. Select it for `knot.splat` too if using Quick Start. |
| A local path works in the editor only | Assign an imported asset or choose a file in `Assets/StreamingAssets`. The picker stores paths inside that folder relative to it. |
