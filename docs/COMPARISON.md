# Three Unity renderers on the same GPU

This comparison measures rendering speed for a static, degree-zero scene. The orbit test changes the camera while every Gaussian stays fixed. See [file playback](FILES.md) for changing geometry and per-frame decoding in Universal Gaussian Splatting.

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
| Universal Gaussian Splatting | ![Universal Gaussian Splatting fixed](devices/comparison-ugs-1000000-fixed.png) | ![Universal Gaussian Splatting orbit](devices/comparison-ugs-1000000-orbit.png) |
| Aras P. | ![Aras P. fixed](devices/comparison-aras-1000000-fixed.png) | ![Aras P. orbit](devices/comparison-aras-1000000-orbit.png) |
| SplatVFX | ![SplatVFX fixed](devices/comparison-vfx-1000000-fixed.png) | ![SplatVFX orbit](devices/comparison-vfx-1000000-orbit.png) |

| Additional captures | Universal Gaussian Splatting | Aras P. | SplatVFX |
| --- | --- | --- | --- |
| 60,000 | [fixed](devices/comparison-ugs-60000-fixed.png) / [orbit](devices/comparison-ugs-60000-orbit.png) | [fixed](devices/comparison-aras-60000-fixed.png) / [orbit](devices/comparison-aras-60000-orbit.png) | [fixed](devices/comparison-vfx-60000-fixed.png) / [orbit](devices/comparison-vfx-60000-orbit.png) |
| 300,000 | [fixed](devices/comparison-ugs-300000-fixed.png) / [orbit](devices/comparison-ugs-300000-orbit.png) | [fixed](devices/comparison-aras-300000-fixed.png) / [orbit](devices/comparison-aras-300000-orbit.png) | [fixed](devices/comparison-vfx-300000-fixed.png) / [orbit](devices/comparison-vfx-300000-orbit.png) |

## How to repeat the comparison

We selected the first two repositories in a [GitHub search sorted by stars](https://github.com/search?q=gaussian+splatting+unity+in%3Aname%2Cdescription&type=repositories&s=stars&o=desc) on December 18, 2026. This is a measure of repository popularity. It excludes commercial products without a public repository.

- [Universal Gaussian Splatting 1.0.0-pre.2](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/tag/v1.0.0-pre.2) uses the public package. Set `MOHOLO_OPTIONAL_IMPORTERS` to let SplatVFX handle SPLAT import and set `flipY = false` to match the other cameras.
- [Aras Pranckevičius’s UnityGaussianSplatting 2.0.0](https://github.com/aras-p/UnityGaussianSplatting/tree/0cc0bf8bb0e9af75ff1c002592024f86057ced58) uses its URP renderer feature and default sorted blending.
- [Keijiro Takahashi’s SplatVFX 0.0.1](https://github.com/keijiro/SplatVFX/tree/b1fd6987f528cae1b6e9445224925bc117c66e97) uses its supplied Visual Effect Graph, importer and default graph capacity. The author describes this implementation as experimental.

Use one Unity 6000.3.8f1 Windows project, URP and Visual Effect Graph 17.3.0, Render Graph, Linear color, Vulkan, no HDR or MSAA, render scale 1.0. The test machine had a GeForce RTX 4090 and Core i9-14900KF. Use the same player in three separate launches with one active renderer at a time. The run order was Aras, SplatVFX, Universal Gaussian Splatting. The desktop window is separate from the camera’s 1920 × 1080 sRGB ARGB32 render texture with a 24-bit depth buffer.

Start with the [60k knot](../Unity/co.moholo.universalgaussiansplatting/Samples~/QuickStart/knot.splat). Select row `(i * 32749) % 60000`, multiply radii by `sqrt(60000 / count)` and jitter added centers by independent uniform offsets of ±0.0175 per axis with NumPy `default_rng(113)` reset for each count. Write the same centers, scales, rotations, colors and opacities as degree-zero binary PLY and SPLAT. Compensate for the SplatVFX importer’s Z reflection by negating position Z and quaternion X and Y in its input.

Use a black background, vertical field of view of 48°, near and far planes of 0.05 and 25, and an object at the origin. Keep the camera 5.4 units away facing the origin. Start on the negative Z axis. For orbit windows rotate around world Y by `22 × sin(π × elapsedSeconds)` degrees. Sample Unity real time after each frame and divide total frames by elapsed seconds. Run 60k, 300k and 1M in that order, fixed then orbit at each count. Repeated samples from one compact object have different overdraw and sorting costs from detailed room captures or higher-order spherical harmonics.
