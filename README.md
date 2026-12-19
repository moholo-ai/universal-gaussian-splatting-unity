# Universal Gaussian Splatting for Unity

**Free, open-source Gaussian splatting for Unity 6.** Drop a capture into a scene or play an animated sequence with your own camera. Load PLY, SPLAT, KSPLAT, SPZ, SOG, glTF and OpenUSD. The MIT-licensed package uses Unity APIs and ships without native libraries.

[Watch the 16-second demo (MP4)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/unity-gaussian-splatting-v2.mp4) · [Device limits](#how-many-gaussians-fit-in-a-frame) · [WebXR](#immersive-webxr) · [File playback](docs/FILES.md) · [Recordings](#on-device-recordings) · [Add a file format](docs/PLUGINS.md)

**1.0.0-pre.3** · [User guide](Unity/co.moholo.universalgaussiansplatting/Documentation~/index.md) · [Downloads](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/tag/v1.0.0-pre.3) · [MIT License](LICENSE)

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

1. In Package Manager, select **Moholo Universal Splatting → Samples → Quick Start → Import**.
2. Drag **Universal Gaussian Splatting (knot)** from the imported sample into an empty scene with a camera.
3. Press Play. For a close view, try a camera at `(0, 0, -5.5)` facing along positive Z with a 45° vertical field of view. The package leaves your camera and controls alone.

## How many Gaussians fit in a frame?

We tested the Quick Start knot in Unity 6.3. Native passthrough used a 1.0.0-pre.3 preview. The other capacity tests used 1.0.0-pre.2. The knot turns in both tests. **Static** keeps the geometry fixed. **Dynamic** changes every Gaussian’s position on every frame using precomputed data in memory. The dynamic test includes packing, GPU uploads, sorting and rendering. The static test reuses the initial upload. For disk reads, decoding and time to first submission, see [file playback](docs/FILES.md).

| Native Unity or mobile browser | Target | Resolution | Static | Dynamic |
| --- | ---: | --- | ---: | ---: |
| Quest 3 · Vulkan | 72 FPS | 2016 × 1760 per eye | 210,000 | 202,000 |
| [Quest 3 · Unity passthrough](docs/WEBXR.md#native-passthrough-capacity) | 72 FPS | 1260 × 1320 per eye | 500,000 | 220,000 |
| Quest Pro · Vulkan | 72 FPS | 1440 × 1200 per eye | 30,000 | 25,000 |
| Galaxy S24 · Vulkan | 60 FPS | 2340 × 1080 | 2,000,000† | 300,000† |
| Galaxy S24 · Vulkan | 30 FPS | 2340 × 1080 | 2,000,000† | 300,000† |
| RTX 4090 · Direct3D 11 | 60 FPS | 1920 × 1080 | 43,000,000 | 1,650,000 |
| Galaxy S20 FE · Vulkan | 60 FPS | 2400 × 1080 | 310,000 | 265,000 |
| Galaxy S20 FE · Vulkan | 30 FPS | 2400 × 1080 | 1,000,000 | 375,000 |
| iPhone 14 · Safari WebGL 2 | 60 FPS | 960 × 540 | 530,000 | 150,000 |
| iPhone 14 · Safari WebGL 2 | 30 FPS | 960 × 540 | 930,000 | 360,000 |

Each number is the highest confirmed count on the tested grid. **†** marks the largest count tested. The device may handle more. Quest 3 VR missed at 211,000 static and 203,000 dynamic. Passthrough used a smaller render target and a different XR runtime. The 72 FPS tests require three six-second confirmations. The mobile tests require 15 seconds. We allow 2% timing tolerance and at most 2% late frames. See [full measurements and repeatability](docs/BENCHMARKS.md).

Quest Pro used 75% render scale. The full-resolution test missed the target even at 1,000. Safari drew one view. Its 60 FPS dynamic repeat reached 140,000.

### Immersive WebXR

| Device | Target | Resolution per eye | Static | Dynamic |
| --- | ---: | --- | ---: | ---: |
| Quest 3 | 72 FPS | 1680 × 1760 | 50,000 | 25,000 |
| Quest Pro | 72 FPS | 935 × 1029 | 40,000 | 15,000 |
| Galaxy S20 FE | 60 FPS | 809 × 755 | 130,000 | 15,000 |
| Galaxy S20 FE | 30 FPS | 809 × 755 | 300,000 | 150,000† |
| Galaxy S26 | 30 FPS | 818 × 755 | 600,000 | 200,000 |
| Galaxy S24 | 30 FPS | 818 × 755 | 350,000† | 150,000† |

[WebXR timing, raw trials and passthrough](docs/WEBXR.md) cover a separate stereo browser workload. The S20 FE confirmed 150,000 dynamic Gaussians at 30 FPS on the first grid and 130,000 on a repeat. The iPhone 14 browser did not offer WebXR. On Quest 3, the wearer saw the animated dancer over the room in native Unity. In WebXR passthrough the wearer saw the dancer disappear intermittently. That test failed visual verification.

### When playback includes file reads

With a new file per frame, the Galaxy S24 and S26 both confirmed 60,000 Gaussians for PLY, SPLAT and SPZ sequences at 60 and 30 FPS. This was the largest sequence size tested. On the S26, a 60,000-Gaussian PLY took 2.64 ms to read and 7.22 ms to decode in separate median timings. Opening it through the player took 49.35 ms to reach the first draw submission at the 60 FPS target. Quest Pro passed at 25,000 Gaussians for both PLY and SPLAT at 72 Hz. The Galaxy S20 FE passed at 60,000 for those sequences at 30 FPS and 10,000 at 60 FPS. The [file benchmarks](docs/FILES.md) include SPZ, SPLATV, read and decode times, first submission, frame timing and captures. These short tests used a separate count grid.

### Desktop comparison

At one million static Gaussians with an orbiting camera, Universal Gaussian Splatting measured **1,190 FPS**, Aras P.’s UnityGaussianSplatting **827 FPS** and Keijiro’s SplatVFX **534 FPS**. These are uncapped Unity application rates on an RTX 4090 rendering the knot into a 1920 × 1080 target in URP. Aras’s renderer opened the same PLY faster. [See the captures, load times and all 54 timing windows](docs/COMPARISON.md).

### On-device recordings

Select a preview to download the MP4. The phones and Windows show 179,630 static and 33,200 animated Gaussians. Quest 3 shows 188,452 static and 33,200 animated Gaussians in the right eye. The [recordings](docs/CANYON.md#device-recordings) run separately from the timing tests.

| Quest 3 | iPhone 14 · Safari | Windows |
| --- | --- | --- |
| [![Quest 3 recording](docs/devices/quest-3-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/quest-3-canyon-wide.mp4) | [![iPhone 14 · Safari recording](docs/devices/iphone-14-safari-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/iphone-14-safari-canyon.mp4) | [![Windows recording](docs/devices/windows-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/windows-canyon.mp4) |

| Galaxy S20 FE | Galaxy S24 | Galaxy S26 |
| --- | --- | --- |
| [![Galaxy S20 FE recording](docs/devices/galaxy-s20-fe-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/galaxy-s20-fe-canyon.mp4) | [![Galaxy S24 recording](docs/devices/galaxy-s24-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/galaxy-s24-canyon.mp4) | [![Galaxy S26 recording](docs/devices/galaxy-s26-canyon.gif)](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/galaxy-s26-canyon.mp4) |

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
