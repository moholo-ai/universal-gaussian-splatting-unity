[Documentation](README.md) / Troubleshooting

# Find the first failing step

Open the [Quick Start scene](TUTORIAL.md#render-the-knot) with one camera. If the knot works, keep the camera and substitute your data. If the same asset works in the Editor and fails on a device, start with [build differences](#works-in-the-editor-only). Check the **first** Console or player-log error before changing rendering settings.

## Installation and import

| Symptom | Check | Next action |
| --- | --- | --- |
| Package Manager rejects the URL | Does it include `?path=/Unity/co.moholo.universalgaussiansplatting#v1.0.0-pre.3`? | Copy the [complete URL](TUTORIAL.md#git-url) or install the release tarball. |
| Duplicate types or assembly names | Look for a package copy under `Assets` and another in Package Manager. | Keep one installation of the base package. Check direct dependencies in `Packages/manifest.json`. |
| A file stays a generic asset | Check the final suffix and importer selector. For a plugin, confirm its Editor assembly compiled. | Verify the installed package version and reimport the file. On text samples remove an unintended `.txt` suffix or leading byte order mark. |
| Another importer owns the extension | Check the active build target's scripting defines. | Set `MOHOLO_OPTIONAL_IMPORTERS` in Player Settings under **Scripting Define Symbols**, let Unity recompile and select **Gaussian Splat Importer** for each intended asset, including the sample knot. |
| The importer says **Not imported** | Inspect the original bytes, header and file length. | Try a small file from the same exporter. If a file refers to neighbors, open it by path with its directory intact. |
| The file picker is disabled | Check the player's **Asset** field. | Clear the assigned asset. Enter the path and press Enter or leave the field to apply it. |

## An empty or incorrect image

1. **Read Status.** Idle suggests no source was requested. For Loading, check file size, requests and worker progress. For Error, read the message. For Ready or Playing, inspect **Count**.
2. **Check a camera submission.** Check an active camera, visible layer, clipping planes and object transform. If the count is positive, inspect `Renderer.SubmitCount` across frames. A submission alone cannot establish that a visible pixel reached the display.
3. **Simplify the scene.** Temporarily disable masks, extra cameras, extra splat players and post-processing. Restore unit scale and opacity. For a baked mask, turn baking off and reload.
4. **Check where the data is.** Inspect **Details → Core Bounds** on the imported file. A model exported far from the origin can be outside the frustum. For a huge background, the camera may already be inside the bounds.

| Picture problem | Likely cause or test |
| --- | --- |
| Upside down | Toggle **Flip Y** once. For custom loaders, check the [frame convention](PLUGINS.md#frame-layout). |
| Only tiny dots | A PLY may only contain XYZ and color. Check for Gaussian scale, rotation and opacity fields. |
| Incorrect color or transparency | Compare the same project color space, SH degree, opacity and antialiasing. Check a custom reader for double conversion of opacity or scales. |
| Actor visible but environment missing | Check that both files were delivered, both players have a nonzero count, and both layers are visible. Inspect them separately before changing render queues. |
| Actor hidden by a background or glass | Test a known front-to-back order and check the material queues. [Transparency options](RENDERING.md#mix-a-background-actor-glass-and-ui) |
| Reduced SH detail | Verify the source degree and **Max SH Degree** at open. Check the device texture limits and the Inspector notes. |
| Black frames or intermittent disappearance | Log source frame, errors and camera submissions. Compare a held pose with a playing clip, then check both eyes. Look for missing frames separately from low throughput. |

## Animation and files

| Symptom | How to isolate it |
| --- | --- |
| No Playback section | Select the loaded player and inspect `Info.FrameCount`. A single frame is a still. Wait for the manifest to finish opening. |
| The first pose stays visible | Press Play and check **Auto Play**. In Edit Mode a URL can show only the first pose. Inspect `Status` and `FramesShown`. |
| A sequence fails partway through | Seek to the failing index. Compare the expanded filename, zero padding, start value and case against the actual folder. |
| A manifest works locally but a URL says a file is missing | Ordinary URL opens fetch a single file. Supply all neighbors with [storage or local staging](SOURCES.md#filesystems-downloads-and-memory). |
| A phone displays fewer application frames during playback | Inspect `SplatClipFrameRate.CurrentRate`, source cadence and thermal state. Check dropped poses independently. |
| A clip stutters even when resolution falls | Compare a paused pose with playback. Inspect decode time, read-ahead and memory. [Profiling workflow](RENDERING.md#isolate-the-expensive-stage) |
| The wrong file returns after reload | `Reopen()` prefers `asset`. Clear the asset before switching permanently to a path. |

## Works in the Editor only

- **No data on device.** Check that the scene references the imported asset or the build includes its raw files. A desktop path inside `Assets` is not a portable runtime filename. Try a small embedded still.
- **No custom loader.** Check `SplatPlugins.Installed` in the player. Ensure `AlwaysLinkAssembly` is in the runtime assembly, startup uses `RuntimeInitializeOnLoadMethod` and the runtime assembly includes the target. Use [the stripped build test](PLUGINS.md#keep-callbacks-in-stripped-players).
- **A shader is missing.** Look for shader compilation errors on the selected graphics API. Keep the base package's `Runtime/Resources` intact. Compare one camera and the default material path on the same target.
- **Only the browser fails.** Inspect the browser Console and Network panel. Check the actual response body, origin permissions and WebAssembly delivery. Try a self-contained file. For XR, verify immersive session support and user permission independently.
- **Only the headset fails.** Show ordinary scene geometry first. Check the camera rig, render scale and each eye. In passthrough compare the application render target with the wearer's view. [XR checks](DEPLOYMENT.md#native-xr-webxr-and-passthrough)

## Report a reproducible issue

Use the [device report form](https://github.com/moholo-ai/universal-gaussian-splatting-unity/issues/new?template=device-report.md). Include the smallest input you can share, or steps that reproduce the issue with the public samples.

```text
Unity and package version or commit
Platform, device, GPU, graphics API, build backend and stripping
Render pipeline, resolution per view, camera count, XR mode
Input format, exporter, number of points and frames, delivery method
Steps from an empty scene
Expected result and observed result
First error, player status, active sort mode, shown and dropped frames
Does the Quick Start knot work on the same target?
```

Remove credentials, private paths and confidential captures. Use the [private reporting process](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/SECURITY.md) for security issues.
