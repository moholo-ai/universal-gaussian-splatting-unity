# Canyon scenes for Unity 6

[Open as a project](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/Canyon-Unity6.zip) · [Import into an existing project](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/Canyon.unitypackage)

Unzip the project, add its folder in Unity Hub, then open a scene in `Assets/Canyon/Scenes` and press Play. The project includes the base package as a local tarball. We built the three scenes with Unity 6000.3.8f1 and the Built-in Render Pipeline.

For an existing project, install Moholo Universal Splatting 1.0.0-pre.3 first. Choose **Assets → Import Package → Custom Package** and import the downloaded Unity package. Leave the sequence files and their manifest together.

| Scene | What to try |
| --- | --- |
| 01 Canyon | Watch a moving camera reveal the rocks, sand and sky. The scene holds 179,630 static Gaussians. |
| 02 Dance | Watch the dancer and moving shadow against the same static background. Each pose adds 33,200 Gaussians. |
| 03 Explore | Drag to orbit. Zoom with the wheel or the on-screen buttons. Pause, advance one pose at a time, or reset the view. |

## How playback works

The environment is a single SPLAT file. The dancer uses 90 numbered SPLAT files, each with 32,000 body Gaussians and 1,200 for the shadow. The manifest lists the frames at 30 poses per second. The scene supplies the bytes from imported assets to the standard sequence loader. Playback works without a server.

The camera can sit inside the background bounds. Automatic transparent sorting can then draw the rocks over the person. The scene sets the background renderer’s `renderQueueOffset` to −1 and the foreground’s to +1. This approach assumes that the foreground stays in front. Intersecting objects require a shared depth order. On WebGL the scene also uses synchronous sorting for the static backdrop.

## Device recordings

The [16-second overview](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/unity-gaussian-splatting-v2.mp4) uses cropped excerpts from real device recordings. The [full previews](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/README.md#on-device-recordings) link to the individual videos. Recording can affect playback speed. The [capacity tests](BENCHMARKS.md) ran separately.

The [Quest 3 retake](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/quest-3-canyon-wide.mp4) uses 188,452 static and 33,200 animated Gaussians. The recorder sampled the right eye before lens distortion, held the camera still and deferred JPEG encoding until the capture ended. The video contains one continuous pass through the animation, with a maximum source gap of 55 ms. Replay returns to the starting pose.

The earlier Quest 3 recording showed a brown haze across the rocks. Splitting the broadest nearby ground Gaussians into smaller ones cleared the view. To try this version in a copy of the demo project, download the [Quest 3 background](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/Canyon-Quest3.splat) and replace the contents of `Assets/Canyon/Canyon.splat`. Keep the existing `.meta` file so the scenes still reference it. The dancer sequence is unchanged. The downloadable project retains its original background. See the [checksums](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/SHA256SUMS-quest3) for the revised background and videos.

The original Quest 3 and Quest Pro videos in the release had long gaps between captured frames. We kept the original files for reference and excluded them from the previews.

## Credits

Moholo created the Gaussian scene and sample code. The character uses [Microsoft Rocketbox](https://github.com/microsoft/Microsoft-Rocketbox) assets. Retain the MIT notice in `Assets/Canyon/Microsoft.txt`. The environment uses [Poly Haven](https://polyhaven.com/license) assets released under CC0. The sample code and Moholo scene data use the [MIT license](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/v1.0.0-pre.3/LICENSE).
