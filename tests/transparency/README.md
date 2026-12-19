# Reproduce the transparency checks

Use an empty Unity 6000.3.8f1 project with Built-in rendering or URP 17.3, Gamma color space, no MSAA, no HDR and no post-processing. Enable the UI, image conversion, physics and particle system modules and install Unity UI. The test writes captures beside the player and exits on completion.

1. Install the UGS package from the same checkout. Import its Quick Start sample.
2. Copy the contents of this test's `Assets` directory into the project's `Assets` directory.
3. In an empty scene, add `BlendTest` to an empty object and assign the Quick Start `knot.splat` to **Knot**. The script creates the camera, splats, UI and test objects. Include only this scene in the build.
4. Add Direct3D 11 and Vulkan to the Windows graphics APIs. Build a standalone player named `Blend.exe` in a writable directory. Run it from that directory. For the Vulkan run, replace `-force-d3d11` with `-force-vulkan`. Use a fresh output directory for each run. Add `-movie` for the 60 additional frames.
5. Run the verifier with Python, Pillow and NumPy. Supply the paths to the captures and the player log.

```text
Blend.exe -force-d3d11 -screen-fullscreen 0 -screen-width 800 -screen-height 512 -logFile player.log
python verify.py captures player.log
```

The tilted pane crosses a single red Gaussian at the vertical centerline. The expected image uses the left half of the splats-last frame and the right half of the splats-first frame. Both reference halves must differ over at least 10,000 pixels. The verifier requires exact RGB agreement across the full frame. The two-pane reference places the splat draw between the two transparent queues. A separate check clears the surface list and compares with the same pipeline's original draw.
