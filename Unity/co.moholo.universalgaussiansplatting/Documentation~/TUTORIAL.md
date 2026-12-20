[Documentation](README.md) / First project

# From an empty scene to a playable build

Start with a known capture, then play an animation, scrub its timeline and build a standalone player. You need Unity 6 and a project with a camera. All data in this walkthrough comes from the public packages. You can finish the first scene without writing code.

| First scene | Second scene |
| --- | --- |
| ![Quick Start knot in Unity](images/knot.png) | ![Orbit Dots in Unity](images/orbit.png) |
| A static capture with 60,000 Gaussians | A 512-point animation with 120 poses |

If you want an existing project with a moving camera, open the [Canyon scenes](CANYON.md) instead. They include a static environment and a separately animated subject.

## Install the package

Use a new 3D project for the first pass. The example pictures use the Built-in Render Pipeline. If you already have a working URP or HDRP project, keep its existing camera and pipeline.

Choose **one** installation method.

### Git URL

In **Window → Package Manager**, use the **+** menu and select **Install package from git URL**. Paste the entire line, including the package subfolder and version tag.

```text
https://github.com/moholo-ai/universal-gaussian-splatting-unity.git?path=/Unity/co.moholo.universalgaussiansplatting#v1.0.0-pre.3
```

### Tarball

Download [the base package](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/co.moholo.universalgaussiansplatting-1.0.0-pre.3.tgz). In Package Manager choose **Install package from tarball** and select the `.tgz` as downloaded. Keep the archive available at the referenced location. For a shared project, store it inside the project outside `Assets` and check that the manifest path works for a teammate.

### Checkout on disk

Clone or download the repository. Choose **Install package from disk** and select `Unity/co.moholo.universalgaussiansplatting/package.json`. The project references your working copy. Use the tagged checkout for reproducible release behavior, or record the commit when testing `main`.

**Check the install.** Package Manager lists **Moholo Universal Splatting**. The Console has no red compiler errors. If you see two copies of the same class, check for a previous copy under `Assets`. [Installation fixes](TROUBLESHOOTING.md#installation-and-import)

## Render the knot

1. In Package Manager select **Moholo Universal Splatting → Samples → Quick Start → Import**.
2. Create an empty scene and save it as `Assets/Knot.unity`. Keep one active camera. Remove other test objects that might block it.
3. Under `Assets/Samples/Moholo Universal Splatting`, open the version folder and **Quick Start**. Drag **Universal Gaussian Splatting (knot)** into the Hierarchy. Leave the object's position at the origin, rotation at zero and scale at one.
4. Set the camera to **Perspective**, position `(0, 0, -5.5)`, rotation `(0, 0, 0)` and vertical Field of View `45`. Try a solid dark background. Ensure its Culling Mask includes the object's layer. Keep the near clip plane below 1 and the far clip plane beyond 10.
5. Enter Play Mode and look at **Game**. Select the splat object. Check the status line and expand **Diagnostics**. Expect 60,000 points and a colored knot. A still has no playback controls.
6. Move the camera slightly to the right. You should see the overlap change. The player does not supply camera controls. Exit Play Mode and save.

**If the view is empty**, check that the prefab's asset is `knot.splat`. If you enabled optional importers, select the file, choose **Gaussian Splat Importer** and reimport it. A nonzero count with no image usually calls for a camera or layer check. [Diagnose an empty view](TROUBLESHOOTING.md#an-empty-or-incorrect-image)

## Animate a second scene

The example extension lets you test animation without finding or downloading a motion capture.

1. Keep the base package installed. Download [Orbit Dots 1.0.0-pre.3](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/co.moholo.splats.example-1.0.0-pre.3.tgz) and install it as a second tarball. Alternatively install `Plugins/co.moholo.splats.example/package.json` from the matching checkout.
2. Duplicate `Knot.unity` as `Orbit.unity`. Open it and remove the knot object. Keep the camera and set its Z position to `-5`.
3. Use a text editor to save `Assets/demo.orbitdots` as plain UTF-8 without a byte order mark. Check the final extension. Its single line is

   ```text
   ORBIT 512
   ```

4. Return to Unity. Select the new asset and click **Add to Active Scene**. Keep the new object's transform at the origin. Expand **Playback** and enable **Auto Play** and **Loop**. Save and press Play.
5. Look for a rippling ring. In **Diagnostics** check for `co.moholo.splats.example`. The 120 source frames at 30 FPS form a four-second loop. Watch **Frames Shown / Dropped** while the camera stays still.
6. Exit Play Mode. With **Preview In Editor** off, use the Scene view and drag **Time (s)** to 1. The shape should change without moving the camera. Enter Play Mode again to resume playback. Try the [C# controller and slider](RUNTIME.md) to expose these actions in your application.

## Replace the example with your capture

Start from a copy of `Knot.unity`. For a single self-contained file, drop it into `Assets`. Select it, inspect the count, then replace the knot in the existing player's **Source → Asset** field. Avoid a second overlapping copy. For large files or data with sidecars, clear **Asset** and set **File or URL** under **Source**. Reload the component.

A real capture may be far from the origin. Frame the object in Scene view, move around the data and align the camera to a useful viewpoint. If the result is inverted, check **Flip Y** before rotating the entire scene. [File and sequence guide](SOURCES.md)

## Build and verify

1. Save both scenes. Open **File → Build Profiles** and choose a desktop target with build support installed. In its scene list enable the intended scene first. Start with `Orbit.unity` to exercise the extra plugin.
2. Build to a fresh folder outside `Assets` and run the player. A spinning scene in the Editor alone cannot confirm player registration.
3. Check the ring on first launch and after restarting. For deployment testing, repeat with **Managed Stripping Level** set to **High**. Check the player log for missing loaders, import failures or unsupported shaders.
4. Repeat on the actual target device. For a project that uses file paths, test away from the machine that holds the source data. For a project using URLs, also test a failed request and a retry.

**Finished** · [Create your own file reader](FORMAT-TUTORIAL.md) · [Build a sequence](SOURCES.md#play-a-sequence) · [Profile the player](RENDERING.md#measure-on-the-target)
