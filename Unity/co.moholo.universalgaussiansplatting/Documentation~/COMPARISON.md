# Comparing three Unity renderers

## Capacity at 60 FPS

Each entry is the largest count confirmed on the tested grid. Select a GPU for its raw measurements or a count for a camera capture. The comparison covers static scenes. See [UGS sequence playback](FILES.md) for animated files.

| GPU · API | Workload | UGS | Aras P. | SplatVFX | Next miss in the same order |
| --- | --- | ---: | ---: | ---: | --- |
| [RTX 4090 · Vulkan](devices/capacity-4090-static.csv) | Static | [32,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-4090-static-ugs-32000000.png) | [14,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-4090-static-aras-14000000.png) | [8,388,608†](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-4090-static-vfx-8388608.png) | 33,000,000 / 15,000,000 / graph limit |
| [Apple M5 Max · Metal](devices/capacity-m5-static.csv) | Static | [10,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-m5-static-ugs-10000000.png) | [7,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-m5-static-aras-7000000.png) | [4,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-m5-static-vfx-4000000.png) | 11,000,000 / 8,000,000 / 5,000,000 |
| [RTX 3080 · Direct3D 12](devices/capacity-3080-static.csv) | Static | [16,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-3080-static-ugs-16000000.png) | [12,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-3080-static-aras-12000000.png) | [7,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-3080-static-vfx-7000000.png) | 17,000,000 / 13,000,000 / 8,000,000 |

† SplatVFX reached the [default graph capacity](https://github.com/keijiro/SplatVFX/blob/b1fd6987f528cae1b6e9445224925bc117c66e97/jp.keijiro.splat-vfx/VFX/Splat.vfx). Higher counts would require editing the graph. The Aras P. version tested accepts up to 16,000,000 Gaussians per asset.

### What the numbers measure

The same Unity URP project renders a 1920 × 1080 offscreen target with Render Graph, Gamma color space, VSync off, no HDR or MSAA. The Windows builds use Unity 6000.3.8f1 and URP 17.3.0. Apple M5 Max uses Unity 6000.6.7f1 and URP 17.6.0. Compare renderers within a row. The separate [Built-in pipeline tests](BENCHMARKS.md) use different rendering settings.

Each run uses the [same knot and turn](BENCHMARKS.md#workloads). Counts are tested for 15 seconds after at least 1.25 seconds of warm-up. A pass requires the [same frame timing thresholds](BENCHMARKS.md#timing), zero interruptions or errors and a successful frame check for every measured interval. We search in steps of 1,000,000 static Gaussians, with an extra trial at the SplatVFX graph limit. The results describe short runs. File reads, scene setup and image readback are outside the timer.

**Static** keeps the geometry fixed while the object turns. All three renderers use the same generated positions, colors, scales, rotations and opacity. The test passes them through a static source in UGS, a binary PLY in Aras P. and the supplied graph with a SplatData object in SplatVFX. Shading and blending differ.

In the CSV, `checks` counts UGS submissions, completed camera callbacks with the expected Aras P. count and valid render resources, or completed camera callbacks with the expected SplatVFX count, live particles and an unculled effect. We checked the resulting images separately. The counters do not measure display presentation.

### Android capacity

We tested the same Unity 6000.3.8f1 URP scene on Android ARM64 with Vulkan at 2340 × 1080. Each trial starts a new player, warms up for at least 1.25 seconds and measures 15 seconds. We let the phone cool between launches if the battery reading exceeds 41 °C. Compare within a row. The separate [Built-in pipeline tests](BENCHMARKS.md) use a different project and search grid.

| Device · target | Workload | UGS | Aras P. | SplatVFX | Next miss in the same order |
| --- | --- | ---: | ---: | ---: | --- |
| [Galaxy S26 · 60 FPS](devices/capacity-s26-60-static.csv) | Static | [3,250,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-s26-60-static-ugs-3250000.png) | [1,500,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-s26-60-static-aras-1500000.png) | [500,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/capacity-s26-60-static-vfx-500000.png) | 3,500,000 / 1,750,000 / 750,000 |

### Device compatibility

The RTX 3080 Vulkan player stopped during Unity initialization before a renderer loaded. A separate headless Direct3D 12 attempt produced no camera submissions. We excluded both attempts. The table uses Direct3D 12 in an active desktop session on an RTX 3080 10 GB. These startup problems cannot be attributed to any of the three renderers.

### Gracia playback at 104,379 Gaussians

On Apple M5 Max, the [Gracia Unity SDK](https://marketplace.unity.com/packages/sdk/gracia-3dgs-4dgs-885433) reported **104,379 Gaussians** when an original MINT file finished loading. We verified motion in two captures during a 15-second run at 1920 × 1080 in Unity 6000.6.7f1 with Metal. No measured interval exceeded 33 ms. This is the count reported at load for one recording. It can vary during playback. The three-renderer tests use a generated workload, so this observation cannot establish a Gracia capacity limit or a performance ranking.

## Earlier static comparison

The following comparison uses a different camera path, Linear color space and three two-second windows per count. See [file playback](FILES.md) for changing geometry and per-frame decoding in Universal Gaussian Splatting.

## Application FPS at 1920 × 1080

Each entry gives the median of three two-second windows after 1.2 seconds of warm-up. Higher is faster. The Windows standalone player rendered into a common offscreen target without a frame cap or VSync. These rates measure Unity frame throughput. A headset or monitor can present fewer frames.

| Gaussians | Camera | Universal Gaussian Splatting | Aras P. | SplatVFX |
| ---: | --- | ---: | ---: | ---: |
| 60,000 | Fixed | 2,584 | 2,124 | 727 |
| 60,000 | Orbit | 2,490 | 2,136 | 728 |
| 300,000 | Fixed | 2,065 | 1,560 | 671 |
| 300,000 | Orbit | 1,962 | 1,566 | 674 |
| 1,000,000 | Fixed | 1,527 | 826 | 529 |
| 1,000,000 | Orbit | 1,190 | 827 | 534 |

[All 54 windows](devices/comparison.csv) include elapsed time, actual frames, median and p95 intervals in milliseconds. All runs reported the requested counts and zero Unity errors. The names in the CSV are `ugs`, `aras` and `vfx` in table order.

## Opening a scene

The following measurements are single observations in milliseconds. Lower is faster. The two PLY columns include reading the same binary PLY at runtime. SplatVFX instantiates an already imported prefab from memory. Its column excludes editor import, scene loading and the original SPLAT read.

| Gaussians | Universal Gaussian Splatting · PLY | Aras P. · PLY | SplatVFX · prefab |
| ---: | ---: | ---: | ---: |
| 60,000 | 60.60 | 54.70 | 4.78 |
| 300,000 | 40.12 | 13.80 | 2.21 |
| 1,000,000 | 107.52 | 44.10 | 33.36 |

[Setup timings](devices/comparison-load.csv) begin before creating the object. They end at the end of the Unity frame after the loader reports completion or the VFX graph reports the target count and live particles. The benchmark checked each loaded count. The first file can include initialization costs. The OS file cache stayed enabled. No GPU fence or screen presentation was timed.

## Visual check

Images are direct camera target readbacks outside the timed windows. The orbit capture freezes the camera at +22°. For each of the six views, we compared the foreground masks of all three renders. With a pixel counted when any RGB channel exceeded 32 out of 255, intersection over union was at least 98% for every pair. This checks framing and visible coverage. Colors, opacity and edge coverage vary by renderer. The table measures each renderer with its own blending and sorting defaults. It does not establish equal image quality.

| 1,000,000 Gaussians | Fixed camera | Orbit endpoint |
| --- | --- | --- |
| Universal Gaussian Splatting | ![Universal Gaussian Splatting fixed](https://raw.githubusercontent.com/moholo-ai/universal-gaussian-splatting-unity/main/docs/devices/comparison-ugs-1000000-fixed.png) | ![Universal Gaussian Splatting orbit](https://raw.githubusercontent.com/moholo-ai/universal-gaussian-splatting-unity/main/docs/devices/comparison-ugs-1000000-orbit.png) |
| Aras P. | ![Aras P. fixed](https://raw.githubusercontent.com/moholo-ai/universal-gaussian-splatting-unity/main/docs/devices/comparison-aras-1000000-fixed.png) | ![Aras P. orbit](https://raw.githubusercontent.com/moholo-ai/universal-gaussian-splatting-unity/main/docs/devices/comparison-aras-1000000-orbit.png) |
| SplatVFX | ![SplatVFX fixed](https://raw.githubusercontent.com/moholo-ai/universal-gaussian-splatting-unity/main/docs/devices/comparison-vfx-1000000-fixed.png) | ![SplatVFX orbit](https://raw.githubusercontent.com/moholo-ai/universal-gaussian-splatting-unity/main/docs/devices/comparison-vfx-1000000-orbit.png) |

| Additional captures | Universal Gaussian Splatting | Aras P. | SplatVFX |
| --- | --- | --- | --- |
| 60,000 | [fixed](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-ugs-60000-fixed.png) / [orbit](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-ugs-60000-orbit.png) | [fixed](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-aras-60000-fixed.png) / [orbit](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-aras-60000-orbit.png) | [fixed](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-vfx-60000-fixed.png) / [orbit](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-vfx-60000-orbit.png) |
| 300,000 | [fixed](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-ugs-300000-fixed.png) / [orbit](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-ugs-300000-orbit.png) | [fixed](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-aras-300000-fixed.png) / [orbit](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-aras-300000-orbit.png) | [fixed](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-vfx-300000-fixed.png) / [orbit](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/comparison-vfx-300000-orbit.png) |

## How to repeat the comparison

We selected the first two repositories in a [GitHub search sorted by stars](https://github.com/search?q=gaussian+splatting+unity+in%3Aname%2Cdescription&type=repositories&s=stars&o=desc) on December 18, 2026. This is a measure of repository popularity. It excludes commercial products without a public repository.

- [Universal Gaussian Splatting 1.0.0-pre.2](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/tag/v1.0.0-pre.2) uses the public package. Set `MOHOLO_OPTIONAL_IMPORTERS` to let SplatVFX handle SPLAT import and set `flipY = false` to match the other cameras.
- [Aras Pranckevičius’s UnityGaussianSplatting 2.0.0](https://github.com/aras-p/UnityGaussianSplatting/tree/0cc0bf8bb0e9af75ff1c002592024f86057ced58) uses its URP renderer feature and default sorted blending.
- [Keijiro Takahashi’s SplatVFX 0.0.1](https://github.com/keijiro/SplatVFX/tree/b1fd6987f528cae1b6e9445224925bc117c66e97) uses its supplied Visual Effect Graph, importer and default graph capacity. The author describes this implementation as experimental.

Use one Unity 6000.3.8f1 Windows project, URP and Visual Effect Graph 17.3.0, Render Graph, Linear color, Vulkan, no HDR or MSAA, render scale 1.0. The test machine had a GeForce RTX 4090 and Core i9-14900KF. Use the same player in three separate launches with one active renderer at a time. The run order was Aras, SplatVFX, Universal Gaussian Splatting. The desktop window is separate from the camera’s 1920 × 1080 sRGB ARGB32 render texture with a 24-bit depth buffer.

Start with the [60k knot](../Samples~/QuickStart/knot.splat). Select row `(i * 32749) % 60000`, multiply radii by `sqrt(60000 / count)` and jitter added centers by independent uniform offsets of ±0.0175 per axis with NumPy `default_rng(113)` reset for each count. Write the same centers, scales, rotations, colors and opacities as degree-zero binary PLY and SPLAT. Compensate for the SplatVFX importer’s Z reflection by negating position Z and quaternion X and Y in its input.

Use a black background, vertical field of view of 48°, near and far planes of 0.05 and 25, and an object at the origin. Keep the camera 5.4 units away facing the origin. Start on the negative Z axis. For orbit windows rotate around world Y by `22 × sin(π × elapsedSeconds)` degrees. Sample Unity real time after each frame and divide total frames by elapsed seconds. Run 60k, 300k and 1M in that order, fixed then orbit at each count. Repeated samples from one compact object have different overdraw and sorting costs from detailed room captures or higher-order spherical harmonics.
