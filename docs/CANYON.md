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

The device recordings sample rendered frames outside the capacity tests. Encoding those frames affects playback speed. Use the benchmark tables for timing. The stereo recordings show one eye before lens distortion.

## Credits

Moholo created the Gaussian scene and sample code. The character uses [Microsoft Rocketbox](https://github.com/microsoft/Microsoft-Rocketbox) assets. Retain the MIT notice in `Assets/Canyon/Microsoft.txt`. The environment uses [Poly Haven](https://polyhaven.com/license) assets released under CC0. The sample code and Moholo scene data use the [MIT license](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/v1.0.0-pre.3/LICENSE).
