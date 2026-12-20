[Documentation](README.md) / Builds

# Ship a Unity player

Use a small scene as a control on every target. Then test the real data and the real camera path. A successful Editor import checks a different part of the system from a built player decoding its first frame.

## Before building

- **Choose a package revision.** Use the tagged [base release](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/tag/v1.0.0-pre.3) or record the Git commit for development features. Keep the base and each external format plugin as direct project dependencies. Store project-relative package paths where practical. Check that the build machine can resolve them.
- **Check the active build profile.** Confirm the scene list, graphics API, scripting backend, render pipeline, target architectures, managed stripping and target-specific scripting defines. Review the Console after a platform switch.
- **Choose how content travels.** Scene references include imported assets. For raw files, plan a [readable path or download](SOURCES.md#choose-an-input). An absolute Editor path will usually fail on another machine. Avoid shipping embedded and raw copies of the same large file.
- **Test removal and startup.** For format extensions, enter Play Mode twice with domain reload disabled. Build with the intended stripping level. The scene should reference only the base player and imported data. [Registration in stripped players](PLUGINS.md#keep-callbacks-in-stripped-players)

## Target checks

| Target | First test | Check before distribution |
| --- | --- | --- |
| Windows, macOS, Linux | Run the built knot scene outside the project folder. | Record the actual graphics API and GPU. Test fresh installs, path case, multiple displays and the lowest supported GPU. |
| Android | Open an embedded still, then an animation. | Check packaged StreamingAssets access, orientation, background and resume, thermal behavior and peak memory. Test the actual device GPU. |
| iOS | Verify a native build on the device when shipping native. | Confirm file delivery, clipping and sustained frame pacing. Safari measurements describe browser playback. |
| Native XR | Start the project's XR runtime and verify both eyes with the knot. | Check stereo, head movement, application frame rate, render scale, pause and resume, and headset sleep. |
| Web | Start with one self-contained asset over a local HTTP server. | Inspect failed requests, response sizes, browser memory, shader errors and fallback graphics paths. |
| Immersive WebXR | Start the project's WebXR integration on a compatible browser and device. | Confirm session mode, actual eye views, per-eye dimensions, camera motion and clean session exit. |

These are project checks. Measured combinations and resolutions are recorded separately in [native and browser results](BENCHMARKS.md), [WebXR results](WEBXR.md) and [renderer comparisons](COMPARISON.md).

## Web builds

A Unity Web build needs a host page and a server that serves its files correctly. For a first pass, use **Build And Run**. On the deployment server, check the browser console and Network panel. Inspect JavaScript, WebAssembly, data and capture requests individually. Verify the content type, any compression headers and the final response after redirects.

Use WebGL 2 as a starting point. Test WebGPU separately if your Unity version and target browsers offer it. Check the graphics API actually selected. Avoid assuming desktop compute features in WebGL 2. Use a single bundled SOG for the web player. The threaded streamed SOG path is unavailable there.

Loading a file from another origin needs permission from the content server. Test with the page hosted at its final origin. Keep credentials and signed download URLs out of public bug reports and screenshots.

### Native XR, WebXR and passthrough

The splat player draws for cameras. Your project supplies XR initialization, input, tracking and any passthrough layer. Installing a format loader does not create an immersive session.

1. First show ordinary Unity geometry through the intended stereo camera setup. Verify a different eye origin for each view. Then substitute the splat object at a comfortable distance.
2. In a browser, check `navigator.xr` and `isSessionSupported("immersive-vr")` or `isSessionSupported("immersive-ar")` in a secure context. Start the session from user interaction. An inline session only verifies the inline path.
3. For passthrough, first verify the live room with a simple virtual object. Preserve the compositor's required alpha and clear settings. Add a still splat, then the animation. Toggle any static background separately so that it cannot cover the room.
4. Test slow head turns, rapid turns, pausing, headset removal and resuming. If the actor disappears between poses, inspect both eyes frame by frame. A timing pass alone cannot establish continuous visibility.
5. Record what the wearer saw separately from a render-target capture. A compositor may add the room after the application draws. A capture can omit that layer even if the wearer sees it.

## A small acceptance test

Run this on a fresh build and a second launch. Save the first failure, one still and a short clip.

| Action | Passing observation |
| --- | --- |
| Open the Quick Start prefab | One visible knot, 60,000 Gaussians, working camera movement |
| Load an animated source | Count and frame metadata match the source. Two distinct poses render. |
| Seek to the last pose, rewind, then resume | Final valid index, index zero, then source frames advance |
| Replace the clip with a still | The old actor disappears. No second player continues drawing the old data. |
| Trigger a missing-file error and retry with a valid path | The UI reports an error and a later open succeeds. |
| Close and reopen multiple times | Resources settle after warm-up. No sustained growth per cycle. |
| Switch away and return | The intended view and playback state recover. |

For an animated target, measure source frame changes alongside application frames. For multiple cameras, inspect each output. [Measurement procedure](RENDERING.md#measure-on-the-target) · [Troubleshooting](TROUBLESHOOTING.md)
