[Documentation](README.md) / Rendering

# Compose a scene and tune it on hardware

Set the camera, scale and visual quality before searching for a performance limit. A Gaussian that fills half the screen can cost more to blend than many small ones in the distance. Count, resolution and camera coverage all matter.

## Place the capture

The player adds a `UniversalGaussianRenderer` to the object. Its settings appear in the player's Inspector. In scripts, use `player.Renderer`. The camera and input remain under your control.

1. Start with one camera, a dark solid background, unit object scale and no post-processing. Verify the [Quick Start knot](TUTORIAL.md#render-the-knot) before switching files.
2. Check the imported asset's **Bounds** and **Core Bounds**. Outliers can make the full bounds much larger than the subject. Use the bulk of the data to choose an initial viewpoint. Bounds are in the data's coordinates. Apply the object's transform and the Y convention when positioning a world-space camera.
3. Verify axes with a recognizable feature such as text or a face. The common frame convention has positive Y down. The renderer flips Y by default. Apply the conversion once.
4. Set near and far clipping planes to include the capture. Check the camera's layer mask and the Game view. An Editor Scene camera can see objects that the game camera excludes.

## Control appearance

| Inspector setting | First experiment | What to watch |
| --- | --- | --- |
| Splat Scale | Start at 1. Increase slightly if a sparse capture has holes. | More overlap can obscure nearby details and increase fill cost. |
| Opacity Scale | Compare against 1 with the same camera. | Changing opacity alters the accumulated color through multiple layers. |
| Max SH Degree | Compare 0 with the original degree while orbiting. | Degree 0 keeps base color. Higher degrees can restore view-dependent highlights when present in the source. |
| Antialiasing | Start with Auto. Compare On at a distance. | Subpixel splats can become less prominent. Inspect thin edges. |
| Max Extent | Keep 0 for the baseline. Test a tighter positive bound separately. | Cutting the tails reduces fragments and changes brightness and softness. |
| Load Effect | Compare None, Fade, Grow and Reveal modes. | Let the transition finish before timing or comparing captures. |

Compare images in the same project color space. In a Linear project the renderer converts display colors to linear light before blending. Overlapping translucent areas can look different in Gamma. Keep lighting, exposure and tone mapping fixed for comparisons.

## Crop with a mask

1. Select the player and choose **Masks → Add Mask**. Use the child mask for this player. A mask outside all renderers with no explicit targets can affect every player.
2. Choose a box, ellipsoid, cylinder or convex shape. Set **Keep Inside** to isolate a subject or **Remove Inside** to cut away an obstruction. Move and scale the mask in Scene view. Use **Feather** to soften the boundary.
3. Test the camera path. A renderer combines up to four masks. For an irregular cut, use the convex shape's handles, up to 14 keys. A convex hull cannot form an inward notch.
4. Choose how much work to do ahead of rendering. For a moving boundary, keep the mask live. **Mask Discard** can remove points before packing animated frames while masks are stationary. For a still with a fixed boundary, **Bake Masks At Load** removes masked points when loading. Reload to recover omitted points after changing the mask.
5. To keep a permanent crop of a still, use **Save Masked Copy...**. Write a new PLY, keep the original and inspect the exported result. Soft edges are baked into opacity.

A smaller visible area alone does not establish that fewer points were loaded or uploaded. Record the loaded count and timings again after a bake or export.

## Mix a background, actor, glass and UI

The renderer sorts Gaussians within a source for the current view. Separate players and ordinary transparent objects have their own submissions. A queue offset can order whole draws when their order is predictable.

| Scene | Starting point |
| --- | --- |
| Opaque wall in front of a capture | Use normal opaque depth. Check material depth writes and the camera's depth range. |
| Static environment behind an animated subject | Use two players. If the environment always belongs behind the actor, try `renderQueueOffset` −1 on the background and +1 on the actor. See [Canyon](CANYON.md#how-playback-works). |
| Two splat clouds that cross one another | Queue offsets order entire draws. For a shared per-Gaussian sort, prepare one combined source with a common coordinate system. |
| Screen Space Overlay UI | Keep the overlay in Unity's canvas system. Check the final display as well as any offscreen captures. |
| Glass or a world-space label that cuts through a cloud | On `main`, follow [Transparency Surfaces](TRANSPARENCY.md). The pre.3 release lacks that setting. Test overlapping panes from both sides. |

## Measure on the target

Start with **Auto** settings. A platform switch changes the defaults previewed by the Editor. In a built player, check the graphics API, active sort mode and view pass. The build log records `SPLAT_DEFAULTS`. The [platform reference](../Unity/co.moholo.universalgaussiansplatting/Documentation~/index.md#performance-options-and-platform-defaults) explains the defaults.

| Target | Budget per application frame |
| --- | ---: |
| 30 FPS | 33.33 ms |
| 60 FPS | 16.67 ms |
| 72 FPS | 13.89 ms |
| 90 FPS | 11.11 ms |

1. **Freeze the conditions.** Record device, power mode, Unity and package versions, pipeline, backend, render dimensions, eye count and target. Disable screen recording for timing. Use a fixed camera path and repeat it after warm-up.
2. **Measure startup separately.** Record read time, time until the first usable pose and time until a camera actually drew it. A cached in-memory animation does not measure disk throughput. [File tests](FILES.md) describe the differences.
3. **Test stationary and moving views.** A stationary camera can reuse sorting work. Orbit the same static scene, then play a clip with the same camera motion. Check source frame advances and dropped frames. A fast application can repeatedly show a stale pose.
4. **Change one variable.** Use the table below to isolate the expensive stage. Restore the baseline before each experiment.
5. **Find the boundary.** Increase the count until one step misses. Narrow the gap, retest both sides, and report the highest repeatable pass with its next miss. A passed ceiling is only a lower bound. Repeat after the device warms up.
6. **Verify the picture.** Record a separate clip, inspect two distinct poses, and check each eye in XR. Look for black frames, flicker, missing background or an incorrect depth order. [Published test method](BENCHMARKS.md#timing)

### Isolate the expensive stage

| Observation | Experiment | Interpretation |
| --- | --- | --- |
| A close view is much slower than a distant view | Lower the render resolution temporarily. | A large improvement implicates pixel work or blending. Inspect coverage and overlap. |
| Orbiting a still is costly | Compare the active sort paths on a device that supports both. Inspect sort counts. | A high CPU sort cost can overlap rendering. Include frame-time spikes in the comparison. |
| Animation stutters while stills look smooth | Pause at a representative pose. Compare decode time, discarded frames, point count and peak memory. | Separate file reads, frame preparation and uploads before lowering image quality. |
| Playback loads many poses ahead and memory spikes | Reduce **Read Ahead** for the clip and retest. | Fewer resident frames may help memory at the cost of less protection against slow reads. |
| One eye or camera runs well, stereo is slow | Hold scene count fixed and record actual per-eye dimensions and submissions. | Extra views and higher pixel counts add work. A desktop window is a different workload. |

The optional **Splat Quality Governor** can trade view-dependent color and resolution for frame time. It does not change point count or select a different SOG level. It is opt-in. To measure the baseline leave it disabled. For XR recovery, enable Frame Timing Stats and check device support. [Governor settings](../Unity/co.moholo.universalgaussiansplatting/Documentation~/index.md#splat-quality-governor-optional-off-by-default)

## Plan for memory

A degree-zero decoded frame contains 14 floats per point for position, scale, rotation, opacity and base color. At four bytes per float, one million points use about **56 MB** in these arrays. Degree 3 adds 45 floats per point for higher bands, about **180 MB** more. These are decimal MB for a dense decoded frame. Packed paths and shared arrays can differ.

Also budget for original bytes, temporary decoding buffers, read-ahead poses, sort buffers, GPU textures, multiple cameras and old data during scene transitions. Measure peak memory during opening and switching. Disk size alone is a poor estimate of that peak.

[Target checklist](DEPLOYMENT.md) · [Resolve rendering issues](TROUBLESHOOTING.md) · [Device measurements](BENCHMARKS.md)
