# Universal Gaussian Splatting for Unity

**Free, open-source Gaussian splatting for Unity 6.** Drop a capture into a scene or play an animated sequence with your own camera. Load PLY, SPLAT, KSPLAT, SPZ, SOG, glTF and OpenUSD. The MIT-licensed package uses Unity APIs and ships without native libraries.

**[Documentation](docs/README.md)** · [Unity package manual](Unity/co.moholo.universalgaussiansplatting/Documentation~/README.md) · [First project tutorial](docs/TUTORIAL.md) · [Supported formats](docs/SOURCES.md) · [C# API](docs/RUNTIME.md) · [Write a plugin](docs/FORMAT-TUTORIAL.md) · [Build for devices](docs/DEPLOYMENT.md) · [Troubleshooting](docs/TROUBLESHOOTING.md)

[Watch the 16-second demo (MP4)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/unity-gaussian-splatting-v2.mp4) · [Device limits](#how-many-gaussians-fit-in-a-frame) · [All counts (CSV)](docs/devices/capacity.csv) · [Renderer comparison](docs/COMPARISON.md) · [WebXR](#immersive-webxr) · [Recordings](#on-device-recordings)

**1.0.0-pre.3** · [Package reference](Unity/co.moholo.universalgaussiansplatting/Documentation~/index.md) · [Downloads](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/tag/v1.0.0-pre.3) · [MIT License](LICENSE)

[![Moving camera and dancer in a sandstone canyon, rendered on iPhone 14 in Safari](docs/devices/iphone-14-safari-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/iphone-14-safari-canyon.mp4)

**[Download the Unity 6 demo project](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/Canyon-Unity6.zip)** · [Import the three scenes](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/Canyon.unitypackage) · [Watch all three scenes](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/windows-all-scenes.mp4) · [Controls and data](docs/CANYON.md)

Explore a static canyon, play a 90-frame SPLAT sequence or orbit the dancer and step through poses. The complete project includes the package. For the scene-only download, install the package first.

Tried the demo? [Share a device report](https://github.com/moholo-ai/universal-gaussian-splatting-unity/issues/new?template=device-report.md) with your hardware, Unity version and what you saw.

## Install with Unity Package Manager

In **Window → Package Manager**, select **+ → Install package from git URL**. Paste the following URL and click **Install**.

```text
https://github.com/moholo-ai/universal-gaussian-splatting-unity.git?path=/Unity/co.moholo.universalgaussiansplatting#v1.0.0-pre.3
```

Without Git, download the **.tgz** from the release and choose **Install package from tarball**. Use one installation method per project.

## See your first splat

[Follow the illustrated Unity tutorial](docs/TUTORIAL.md) to render the knot, animate a second scene and verify a standalone build.

1. In Package Manager, select **Moholo Universal Splatting → Samples → Quick Start → Import**.
2. Drag **Universal Gaussian Splatting (knot)** from the imported sample into an empty scene with a camera.
3. Press Play. For a close view, try a camera at `(0, 0, -5.5)` facing along positive Z with a 45° vertical field of view. The package leaves your camera and controls alone.

## How many Gaussians fit in a frame?

| Native Unity or mobile browser | Target | Resolution | Static | Dynamic |
| --- | ---: | --- | ---: | ---: |
| Quest 3 · Vulkan | 72 FPS | 2016 × 1760 per eye | 210,000 | 202,000 |
| [Quest 3 · Unity passthrough](docs/WEBXR.md#native-passthrough-capacity) | 72 FPS | 1260 × 1320 per eye | 500,000 | 220,000 |
| Quest Pro · Vulkan | 72 FPS | 1440 × 1200 per eye | 30,000 | 25,000 |
| Galaxy S26 · Vulkan | 60 FPS | 2340 × 1080 | 3,200,000 | 550,000 |
| Galaxy S26 · Vulkan | 30 FPS | 2340 × 1080 | 7,000,000 | 1,100,000 |
| Galaxy S24 · Vulkan | 60 FPS | 2340 × 1080 | 2,000,000 | 350,000 |
| Galaxy S24 · Vulkan | 30 FPS | 2340 × 1080 | 2,600,000 | 300,000† |
| RTX 4090 · Direct3D 11 | 60 FPS | 1920 × 1080 | 43,000,000 | 1,650,000 |
| RTX 3080 · Direct3D 11 · shared GPU | 60 FPS | 1920 × 1080 | 12,000,000 | 800,000 |
| Galaxy S20 FE · Vulkan | 60 FPS | 2400 × 1080 | 310,000 | 265,000 |
| Galaxy S20 FE · Vulkan | 30 FPS | 2400 × 1080 | 1,000,000 | 375,000 |
| iPhone 14 · Safari WebGL 2 | 60 FPS | 960 × 540 | 530,000 | 150,000 |
| iPhone 14 · Safari WebGL 2 | 30 FPS | 960 × 540 | 930,000 | 360,000 |

† The device met the target at the highest count tested.

[Measurements](docs/BENCHMARKS.md#timing) · [File playback](docs/FILES.md)

### Immersive WebXR

| Device | Target | Resolution per eye | Static | Dynamic |
| --- | ---: | --- | ---: | ---: |
| Quest 3 | 72 FPS | 1680 × 1760 | 50,000 | 25,000 |
| Quest Pro | 72 FPS | 935 × 1029 | 40,000 | 15,000 |
| iPhone 14 · Safari + WebXR polyfill | 60 FPS | 633 × 585 | 75,000 | 60,000 |
| iPhone 14 · Safari + WebXR polyfill | 30 FPS | 633 × 585 | 500,000 | 250,000 |
| Galaxy S20 FE | 60 FPS | 809 × 755 | 130,000 | 15,000 |
| Galaxy S20 FE | 30 FPS | 809 × 755 | 300,000 | 200,000 |
| Galaxy S26 | 30 FPS | 818 × 755 | 600,000 | 200,000 |
| Galaxy S24 | 30 FPS | 818 × 755 | 350,000† | 150,000† |

† The device met the target at the highest count tested.

[WebXR data and passthrough recordings](docs/WEBXR.md) · [iPhone stereo clip](docs/devices/webxr-iphone-14-polyfill-10000.gif)

### UGS position streaming · development build

| GPU · API | Target | Resolution | Full frame | Positions only |
| --- | ---: | ---: | ---: | ---: |
| RTX 4090 · Direct3D 11 | 60 FPS | 1920 × 1080 | 1,650,000 | 4,000,000 |
| RTX 3080 · Direct3D 11 · shared GPU | 60 FPS | 1920 × 1080 | 800,000 | 1,750,000 |

[RTX 4090 data](docs/BENCHMARKS.md#position-streaming-on-rtx-4090) · [RTX 3080 data](docs/BENCHMARKS.md#windows-on-rtx-3080) · [4,000,000 in motion](docs/devices/rtx-4090-positions-4000000.gif) · [Source API](docs/PLUGINS.md#streaming-positions)

### Desktop comparison

[60 FPS · 1920 × 1080 · URP](docs/COMPARISON.md#capacity-at-60-fps)

| GPU · API | Workload | UGS | Aras P. | SplatVFX |
| --- | --- | ---: | ---: | ---: |
| RTX 4090 · Vulkan | Static | 32,000,000 | 14,000,000 | 8,388,608† |
| Apple M5 Max · Metal | Static | 10,000,000 | 7,000,000 | 4,000,000 |
| RTX 3080 · Direct3D 12 | Static | 16,000,000 | 12,000,000 | 7,000,000 |

† SplatVFX reached its [default graph capacity](docs/COMPARISON.md#capacity-at-60-fps).

### Static rendering with an orbiting camera

| RTX 4090 · Vulkan · URP · 1920 × 1080 | UGS | Aras P. | SplatVFX |
| --- | ---: | ---: | ---: |
| 1,000,000 Gaussians | 1,190 FPS | 827 FPS | 534 FPS |

[Uncapped application FPS](docs/COMPARISON.md#application-fps-at-1920--1080) · [Load times](docs/COMPARISON.md#opening-a-scene) · [Captures](docs/COMPARISON.md#visual-check) · [54 timing windows](docs/devices/comparison.csv)

### Android comparison

[2340 × 1080 · Vulkan · URP](docs/COMPARISON.md#android-capacity)

| Device · target | Workload | UGS | Aras P. | SplatVFX |
| --- | --- | ---: | ---: | ---: |
| Galaxy S26 · 60 FPS | Static | 3,250,000 | 1,500,000 | 500,000 |

### On-device recordings

[Recording details](docs/CANYON.md#device-recordings)

| Quest 3 | iPhone 14 · Safari | Windows |
| --- | --- | --- |
| [![Quest 3 recording](docs/devices/quest-3-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/quest-3-canyon-wide.mp4) | [![iPhone 14 · Safari recording](docs/devices/iphone-14-safari-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/iphone-14-safari-canyon.mp4) | [![Windows recording](docs/devices/windows-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/windows-canyon.mp4) |

| Galaxy S20 FE | Galaxy S24 | Galaxy S26 |
| --- | --- | --- |
| [![Galaxy S20 FE recording](docs/devices/galaxy-s20-fe-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/galaxy-s20-fe-canyon.mp4) | [![Galaxy S24 recording](docs/devices/galaxy-s24-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/galaxy-s24-canyon.mp4) | [![Galaxy S26 recording](docs/devices/galaxy-s26-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/galaxy-s26-canyon.mp4) |

## Bring your own data

[Choose a data source](docs/SOURCES.md) · [Create a sequence](docs/SOURCES.md#play-a-sequence) · [Tune rendering](docs/RENDERING.md) · [Glass and world-space UI (development)](docs/TRANSPARENCY.md)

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

[Write a new format reader](docs/FORMAT-TUTORIAL.md) with a plain-text file, a working C# parser and a Unity screenshot to check your result.

Install independent format plugins through Unity Package Manager. See the [plugin guide](docs/PLUGINS.md) for an animated example and a package generator.

For a custom format, import **Custom Format Module** from Samples. It demonstrates detection, loader registration and frame access. See [contributing](CONTRIBUTING.md) for tests and issue reporting.

## License

Use the plugin and samples in personal and commercial projects under the [MIT License](LICENSE). Include the copyright and license notice when distributing copies or substantial portions of the software. Check the rights to any captures you import separately.
