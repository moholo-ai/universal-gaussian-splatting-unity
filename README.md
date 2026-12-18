# Universal Gaussian Splatting for Unity

Open a Gaussian capture, drop it into a Unity 6 scene and view it through your own camera. One component handles file loading, playback, masks and render settings. The package uses Unity APIs and ships without native libraries.

**1.0.0-pre.2** · [User guide](Unity/co.moholo.universalgaussiansplatting/Documentation~/index.md) · [Downloads](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/tag/v1.0.0-pre.2) · [MIT License](LICENSE)

![Reference rendering of the Quick Start sample, a trefoil knot made of 60,000 colored Gaussians](docs/knot.png)

## Install with Unity Package Manager

In **Window → Package Manager**, select **+ → Install package from git URL**. Paste the following URL and click **Install**.

```text
https://github.com/moholo-ai/universal-gaussian-splatting-unity.git?path=/Unity/co.moholo.universalgaussiansplatting#v1.0.0-pre.2
```

Without Git, download the **.tgz** from the release and choose **Install package from tarball**. Use one installation method per project.

## See your first splat

1. In Package Manager, select **Moholo Universal Splatting → Samples → Quick Start → Import**.
2. Drag **Universal Gaussian Splatting (knot)** from the imported sample into an empty scene with a camera.
3. Press Play. For a close view, try a camera at `(0, 0, -5.5)` facing along positive Z with a 45° vertical field of view. The package leaves your camera and controls alone.

## How many Gaussians fit in a frame?

We tested the Quick Start knot in Unity 6.3 with the free 1.0.0-pre.2 package. The knot turns in both tests. **Static** keeps the geometry fixed. **Dynamic** changes every Gaussian’s position on every frame using precomputed data in memory. Timings include uploads and rendering and exclude decoding and network transfer.

| Device and rendering mode | Target | Render size | Static · count and FPS | Dynamic · count and FPS |
| --- | ---: | --- | ---: | ---: |
| Quest 3 · standalone Vulkan | 72 FPS | 2016 × 1760 per eye | 210,000 · 71.35 | 190,000 · 70.92 |
| Quest Pro · standalone Vulkan | 72 FPS | 1440 × 1200 per eye | 30,000 · 71.63 | 25,000 · 71.82 |
| Galaxy S20 FE · Android Vulkan | 60 FPS | 2400 × 1080 | 300,000 · 59.10 | 250,000 · 59.03 |
| Galaxy S20 FE · Android Vulkan | 30 FPS | 2400 × 1080 | 1,000,000 · 29.53 | 300,000 · 29.52 |
| iPhone 14 · Safari WebGL 2 | 60 FPS | 960 × 540 | 500,000 · 59.62 | 150,000 · 59.95 |
| iPhone 14 · Safari WebGL 2 | 30 FPS | 960 × 540 | 500,000 · 29.98 | 300,000 · 29.82 |

These are the largest counts that passed a short test on each grid, with 2% timing tolerance. The Quest tests used two eyes and three six-second windows. Each phone drew one view for 15 seconds. Screen coverage, overlap, lighting and session length all affect performance.

- **Quest Pro** used 75% render scale. At the default 1920 × 1584 per eye, none of the counts tested met the target.
- **iPhone 14** reached the initial static test ceiling at both targets. The follow-up had missing timing records and variable results. It confirmed 225,000 at 59.89 FPS and missed the 30 FPS cutoff at 500,000. Treat 500,000 as a best observed result. Native iOS and immersive WebXR performance remain unverified.

### When playback includes file reads

With a new file per frame, Quest Pro passed at 25,000 Gaussians for both PLY and SPLAT at 72 Hz. The Galaxy S20 FE passed at 60,000 for those sequences at 30 FPS and 10,000 at 60 FPS. The [file benchmarks](docs/FILES.md) include SPZ, SPLATV, read and decode times, first submission, frame timing and captures. These short tests used a separate count grid.

### Desktop comparison

At one million static Gaussians with an orbiting camera, Universal Gaussian Splatting measured **1,190 FPS**, Aras P.’s UnityGaussianSplatting **827 FPS** and Keijiro’s SplatVFX **534 FPS**. These are uncapped Unity application rates on an RTX 4090 rendering the knot into a 1920 × 1080 target in URP. Aras’s renderer opened the same PLY faster. [See the captures, load times and all 54 timing windows](docs/COMPARISON.md).

### On-device captures

| Device | Static | Dynamic · pose A | Dynamic · pose B |
| --- | --- | --- | --- |
| Quest 3 | ![210,000 static](docs/devices/quest-3-fine-static-72-210000-right.png) | ![190,000 dynamic A](docs/devices/quest-3-fine-dynamic-72-190000-right.png) | ![190,000 dynamic B](docs/devices/quest-3-fine-dynamic-72-190000-b-right.png) |
| Quest Pro | ![30,000 static](docs/devices/quest-pro-s75-static-72-30000-right.png) | ![25,000 dynamic A](docs/devices/quest-pro-s75-dynamic-72-25000-right.png) | ![25,000 dynamic B](docs/devices/quest-pro-s75-dynamic-72-25000-b-right.png) |
| Galaxy S20 FE · 60 FPS target | ![300,000 static](docs/devices/galaxy-s20-fe-static-60-300000.png) | ![250,000 dynamic A](docs/devices/galaxy-s20-fe-dynamic-60-250000.png) | ![250,000 dynamic B](docs/devices/galaxy-s20-fe-dynamic-60-250000-b.png) |
| Galaxy S20 FE · 30 FPS target | ![1 million static](docs/devices/galaxy-s20-fe-static-30-1000000.png) | ![300,000 dynamic A](docs/devices/galaxy-s20-fe-dynamic-30-300000.png) | ![300,000 dynamic B](docs/devices/galaxy-s20-fe-dynamic-30-300000-b.png) |
| iPhone 14 · 60 FPS target | ![500,000 static](docs/devices/iphone-14-safari-static-60-500000.png) | ![150,000 dynamic A](docs/devices/iphone-14-safari-dynamic-60-150000.png) | ![150,000 dynamic B](docs/devices/iphone-14-safari-dynamic-60-150000-b.png) |
| iPhone 14 · 30 FPS target | ![500,000 static](docs/devices/iphone-14-safari-static-30-500000.png) | ![300,000 dynamic A](docs/devices/iphone-14-safari-dynamic-30-300000.png) | ![300,000 dynamic B](docs/devices/iphone-14-safari-dynamic-30-300000-b.png) |

Unity captured these images after timing. The headset rows show the right eye. Some eye textures in earlier trials showed an extra fragment at the edge. The [benchmark guide](docs/BENCHMARKS.md) includes both eyes, raw timings, failed counts and repeat runs.

## Bring your own data

| Source | How to open it |
| --- | --- |
| 3DGS or compressed PLY, SPLAT, KSPLAT, SPZ, SOG | Drop the file into Assets, select it and click **Add to Active Scene**. |
| glTF with Gaussian splats or OpenUSD Gaussian particles | Choose **Gaussian Splat Importer** for a self-contained file. Use a path when the asset has companion files. |
| Large binary PLY or folders of numbered frames | Add **GameObject → Moholo → Universal Gaussian Splatting** and choose a file or enter the folder path in **Source**. |
| Streamed SOG | Open the local or HTTPS `lod-meta.json` index on a threaded platform. Use a single SOG file on WebGL. |
| Animated SPLATV (experimental) | Import a `.splatv` file and use the playback controls. |

For builds, assign an imported asset or put files under `Assets/StreamingAssets` and use a relative path. Importer conflict with another package? Add `MOHOLO_OPTIONAL_IMPORTERS` to **Player Settings → Scripting Define Symbols** and select the importer per file. With this define, choose **Gaussian Splat Importer** for the sample’s `knot.splat` too.

## Load from C#

```csharp
using Moholo.UniversalGaussianSplatting;
using UnityEngine;

public sealed class OpenCapture : MonoBehaviour
{
    void Start()
    {
        var viewer = gameObject.AddComponent<UniversalGaussianSplatting>();
        viewer.onError.AddListener(message => Debug.LogError(message));
        viewer.Open("scenes/garden.spz"); // Assets/StreamingAssets/scenes/garden.spz
    }
}
```

## Add a plugin

Install independent format plugins through Unity Package Manager. See the [plugin guide](docs/PLUGINS.md) for an animated example and a package generator.

For a custom format, import **Custom Format Module** from Samples. It demonstrates detection, loader registration and frame access. See [contributing](CONTRIBUTING.md) for tests and issue reporting.

## License

Use the plugin and samples in personal and commercial projects under the [MIT License](LICENSE). Include the copyright and license notice when distributing copies or substantial portions of the software. Check the rights to any captures you import separately.
