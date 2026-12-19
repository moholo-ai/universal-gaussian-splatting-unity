# Universal Gaussian Splatting for Unity

Open a Gaussian capture, drop it into a Unity 6 scene and view it through your own camera. One component handles file loading, playback, masks and render settings. The package uses Unity APIs and ships without native libraries.

**1.0.0-pre.3** · [User guide](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/v1.0.0-pre.3/Unity/co.moholo.universalgaussiansplatting/Documentation~/index.md) · [Downloads](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/tag/v1.0.0-pre.3) · [MIT License](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/v1.0.0-pre.3/LICENSE)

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

On Quest 3, a turning version of the sample reached 71.35 FPS with 210,000 static Gaussians and 70.92 FPS with 190,000 Gaussians changing position every frame. Each count passed three six-second runs within 2% of 72 FPS at 2016 × 1760 per eye. The animation used precomputed positions in memory. Results depend on coverage, overlap and lighting. Some headset captures showed an extra fragment at the edge.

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

Install independent format plugins through Unity Package Manager. See the [plugin guide](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/v1.0.0-pre.3/docs/PLUGINS.md) for an animated example and a package generator.

For a custom format, import **Custom Format Module** from Samples. It demonstrates detection, loader registration and frame access. See [contributing](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/v1.0.0-pre.3/CONTRIBUTING.md) for tests and issue reporting.

## License

Use the plugin and samples in personal and commercial projects under the [MIT License](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/v1.0.0-pre.3/LICENSE). Include the copyright and license notice when distributing copies or substantial portions of the software. Check the rights to any captures you import separately.
