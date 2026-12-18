# Measuring Gaussian capacity on a device

The benchmark asks how many degree-zero Gaussians a device can load and draw at the target frame rate while the view changes. Every scene uses the same procedural knot. A room scan with different depth, splat sizes, overlap, clipping, transparency or spherical harmonics can have a different limit.

## Device coverage

| Device | Application FPS target | Static and dynamic coverage |
| --- | --- | --- |
| Quest 3 | 72 | Native multiview measurements below |
| Quest Pro | 72 | Native multiview measurements at two resolutions below |
| Galaxy S20 FE | 30 and 60 | Native Vulkan and [file playback](FILES.md) |
| Galaxy S9 | 30 and 60 | Unmeasured |
| Galaxy S8 | 30 and 60 | Unmeasured |
| iPhone 11 | 30 and 60 | Unmeasured |
| iPhone 14 | 30 and 60 | Safari WebGL 2 at 960 × 540 |
| HoloLens 2 | 60 | Unmeasured |

The HoloLens target follows [Microsoft’s hologram stability guidance](https://learn.microsoft.com/en-us/windows/mixed-reality/develop/advanced-concepts/hologram-stability). Unmeasured devices have no verified capacity yet. For phones, test the two targets separately at the same resolution. Do not extrapolate a 30 FPS count by doubling a 60 FPS result.

The Quest results use native Unity players. The Safari results use a single WebGL canvas. No device has a verified immersive WebXR count yet.

## Workloads

- **Static** keeps all Gaussian attributes fixed. The whole knot turns through ±22° so the renderer must update the view and depth order.
- **Dynamic** uses the same turn plus a deformation of every Gaussian center. A memory-backed source cycles through 16 precomputed shapes. On every Unity frame the test requests the next frame through the player's public seek API. The timed work includes packing, uploads, sorting and rendering. It excludes file I/O, network traffic and codec decoding. Each measured interval must advance the player's source frame.
- Start with the 60,000-splat Quick Start knot. Visit source indices in steps of 32,749 modulo 60,000. Beyond the first pass, jitter the centers independently by up to 0.0175 scene units per axis using seed 113. Multiply radii by the square root of 60,000 divided by the new count to keep approximate surface coverage comparable.
- Use Unity 6000.3.8f1, Built-in rendering, no MSAA, the default sort selection and the free base package 1.0.0-pre.2. On Quest, use an ARM64 IL2CPP player with Vulkan and single-pass multiview. Verify that a running XR display reports 72 Hz and the camera is stereo. Record eye resolution separately for each headset. The two eyes draw the same scene, so the count is per scene.

## Timing

Allow at least 1.25 seconds to warm up at each count. A binary search over a fixed list uses three-second probes. A candidate must then pass three separate six-second windows on Quest. An interruption invalidates that window. Retry it after the headset wakes. If a confirmation misses the target, step down and repeat.

Measure elapsed time with Unity's unscaled real-time clock across consecutive player frames. Report the actual frame count divided by elapsed time. The target allows 2% timing tolerance and at most 2% of intervals longer than 1.5 frame budgets. At 72 Hz these cutoffs are 70.56 FPS and 20.83 ms. Require a renderer submission for every frame, zero new Unity errors and, for dynamic tests, at least one source frame change per rendered frame. Do not use the display's refresh rate as the measured rate. These measurements cover application frames. They cannot diagnose headset compositor reprojection or guarantee long-session thermal performance.

The next higher tested count is a short probe or failed confirmation. The bound applies only to this workload and search grid. Image readback and PNG encoding happen outside the timing windows. The native headset captures show the eye render targets before lens distortion. Static and two dynamic poses allow a visual check that the renderer drew the scene and deformation changed it.

## Measurements

### Quest 3 at 72 Hz

Tested with base 1.0.0-pre.2 on Android 14, Adreno 740, Unity 6000.3.8f1 and Oculus XR Plugin 4.5.2. The display reported 72 Hz at 2016 × 1760 per eye. The renderer selected CPU counting sort and the GPU view pass. Each count below is the number loaded into the renderer. Visible fragments depend on culling and overlap.

#### Finer search in steps of 5,000

The second search narrowed the interval around the initial limits with the same released package. Each row shows three separate confirmations and the next higher count that missed at least one threshold.

| Workload | Count | FPS by confirmation window | 95th percentile frame time by window | Combined FPS | Next probe |
| --- | ---: | --- | --- | ---: | --- |
| Static | 210,000 | 71.42, 71.19, 71.43 | 14.60, 14.62, 14.59 ms | 71.35 | 215,000 at 70.40 FPS |
| Dynamic | 190,000 | 70.76, 70.96, 71.02 | 14.89, 14.97, 14.92 ms | 70.92 | 195,000 at 70.27 FPS |

[Download the finer search as CSV](devices/quest-3-fine.csv). The source advanced on all 1,278 dynamic frames at the confirmed count.

| Pose | Left eye | Right eye |
| --- | --- | --- |
| Static | [Full size](devices/quest-3-fine-static-72-210000-left.png) | [Full size](devices/quest-3-fine-static-72-210000-right.png) |
| Dynamic A | [Full size](devices/quest-3-fine-dynamic-72-190000-left.png) | [Full size](devices/quest-3-fine-dynamic-72-190000-right.png) |
| Dynamic B | [Full size](devices/quest-3-fine-dynamic-72-190000-b-left.png) | [Full size](devices/quest-3-fine-dynamic-72-190000-b-right.png) |

#### Initial search in steps of 25,000 near the limit

| Workload | Count | FPS by confirmation window | 95th percentile frame time by window | Combined FPS | Next probe |
| --- | ---: | --- | --- | ---: | --- |
| Static | 200,000 | 71.98, 71.52, 71.98 | 14.14, 14.29, 14.08 ms | 71.83 | 225,000 at 68.76 FPS |
| Dynamic | 175,000 | 71.99, 71.99, 71.98 | 14.28, 14.36, 14.36 ms | 71.98 | 200,000 at 69.21 FPS |

[Download uninterrupted trials as CSV](devices/quest-3.csv). A few attempts were interrupted by headset sleep. The test discarded those attempts and repeated the same count. The aggregate rate divides total application frames by the total duration of the three confirmations. The player reported 1,296 source changes across 1,296 dynamic frames.

| Pose | Left eye | Right eye |
| --- | --- | --- |
| Static | [Full size](devices/quest-3-static-72-200000-left.png) | [Full size](devices/quest-3-static-72-200000-right.png) |
| Dynamic A | [Full size](devices/quest-3-dynamic-72-175000-left.png) | [Full size](devices/quest-3-dynamic-72-175000-right.png) |
| Dynamic B | [Full size](devices/quest-3-dynamic-72-175000-b-left.png) | [Full size](devices/quest-3-dynamic-72-175000-b-right.png) |

The static left-eye readback contains an extra colored patch along the right edge. The original PNG is retained for inspection. The right-eye capture and both animated pairs are clear. Both animation poses were captured with the same object orientation so the deformation can be inspected independently of the turn.

#### Repeating the test after an animation fix

A separate Android test found that seeking with a fixed camera could reuse a stale GPU view. After adding the frame data version to the view cache key, all 35 playback and rendering checks passed on Quest 3. The [repeat sweep on that development build](devices/quest-3-repeat.csv) confirmed 200,000 static at 71.72 FPS and 175,000 dynamic at 71.98 FPS on the same count grid.

The edge fragment appeared intermittently on both static and dynamic frames during follow-up tests. Both a blit and a direct texture copy showed the fragment on the same frame. Its visibility through the headset lenses remains unverified.

### Quest Pro at 72 Hz

The Quest Pro ran Android 14 on an Adreno 650. The first search used the same Unity player and scene as the initial Quest 3 search. At the default 1920 × 1584 per eye, **no tested count met the target**, including the 1,000-Gaussian minimum. The sample scales up the remaining splats as the count falls, keeping coverage high. A separate 25,000-Gaussian check at that resolution measured 47.68 FPS static and 45.68 FPS dynamic. See [full-resolution trials](devices/quest-pro-full.csv).

Setting Unity's `XRSettings.eyeTextureResolutionScale` to 0.75 gave **1440 × 1200 per eye**. The test waited 120 frames after the resolution change, checked the display rate again and used the same acceptance criteria. The search used steps of 2,500 near the limit.

| Workload | Count | FPS by confirmation window | 95th percentile frame time by window | Combined FPS | Next probe |
| --- | ---: | --- | --- | ---: | --- |
| Static | 30,000 | 71.58, 71.73, 71.59 | 14.28, 14.46, 14.36 ms | 71.63 | 32,500 at 69.60 FPS |
| Dynamic | 25,000 | 71.82, 71.82, 71.81 | 14.37, 14.59, 14.35 ms | 71.82 | 27,500 at 70.14 FPS |

[Download reduced-resolution trials](devices/quest-pro-s75.csv). All 1,293 dynamic frames advanced the source. These results apply to the indicated eye texture size. The two headsets rendered different numbers of pixels.

| Pose | Left eye | Right eye |
| --- | --- | --- |
| Static | [Full size](devices/quest-pro-s75-static-72-30000-left.png) | [Full size](devices/quest-pro-s75-static-72-30000-right.png) |
| Dynamic A | [Full size](devices/quest-pro-s75-dynamic-72-25000-left.png) | [Full size](devices/quest-pro-s75-dynamic-72-25000-right.png) |
| Dynamic B | [Full size](devices/quest-pro-s75-dynamic-72-25000-b-left.png) | [Full size](devices/quest-pro-s75-dynamic-72-25000-b-right.png) |

### Galaxy S20 FE on Android

The SM-G780G ran Android 13 on an Adreno 650. The ARM64 Vulkan player used a single 2400 × 1080 view, CPU counting sort and the GPU view pass. As on iPhone, a passing probe needed a 15-second confirmation. See the [search and confirmation windows](devices/galaxy-s20-fe.csv) and [separate file tests](FILES.md).

| Target | Static | Dynamic | First higher count that missed, static / dynamic |
| --- | --- | --- | --- |
| 60 FPS | [300,000 at 59.10](devices/galaxy-s20-fe-static-60-300000.png) | 250,000 at 59.03 · [A](devices/galaxy-s20-fe-dynamic-60-250000.png) / [B](devices/galaxy-s20-fe-dynamic-60-250000-b.png) | 350,000 / 300,000 |
| 30 FPS | [1,000,000 at 29.53](devices/galaxy-s20-fe-static-30-1000000.png) | 300,000 at 29.52 · [A](devices/galaxy-s20-fe-dynamic-30-300000.png) / [B](devices/galaxy-s20-fe-dynamic-30-300000-b.png) | 1,200,000 / animation grid ended |

Chrome 159 reported support for immersive VR and AR over a secure localhost connection. The Unity WebGL player loaded, then the immersive request timed out at a camera permission prompt. The Quest Pro browser also returned no immersive measurements.

### iPhone 14 in Safari

The iPhone 14 ran iOS 18.3.1 and Safari 18.3. Unity WebGL 2 drew a single 960 × 540 canvas with CPU counting sort, no MSAA and the GPU view pass off. The scene was 5.4 units in front of a camera with a 48° vertical field of view. The device used the same resampling, animation and timing thresholds as the headsets. Each candidate needed one continuous 15-second confirmation at the requested rate. These figures describe an in-memory animation in Safari. They do not measure native Metal performance.

| Target | Workload | Count | Mean FPS | 95th percentile | Late intervals | Higher test |
| ---: | --- | ---: | ---: | ---: | ---: | --- |
| 60 | Static | 500,000 | 59.62 | 18 ms | 0 / 895 | 600,000 at 54.54 FPS in the follow-up |
| 60 | Dynamic | 150,000 | 59.95 | 17 ms | 0 / 900 | 175,000 at 54.73 FPS |
| 30 | Static | 500,000 | 29.98 | 34 ms | 0 / 450 | 600,000 at 28.98 FPS in the follow-up |
| 30 | Dynamic | 300,000 | 29.82 | 34 ms | 4 / 448 | 350,000 at 27.50 FPS |

[Download the Safari trial records](devices/iphone-14-safari.csv). The first search capped static at 500,000 and dynamic at 200,000. The dynamic test advanced the source on all 900 measured frames at 60 FPS. At 30 FPS the first sweep passed 200,000 at 29.94 FPS. A separate extended sweep passed 300,000 with all 448 source changes recorded.

**Static repeatability.** The first search reached its static ceiling. The extended static search lost some telemetry, so its CSV entries are partial. It confirmed 225,000 at 59.89 FPS after 250,000 missed the late-frame criterion. At 30 FPS the follow-up measured 29.38 FPS at 500,000, below the 29.40 FPS cutoff. It did not return a final passing count for 30 FPS. The first run’s 500,000 is the highest confirmed short run, with no evidence yet that it is sustainable.

| Target | Static | Dynamic · pose A | Dynamic · pose B |
| --- | --- | --- | --- |
| 60 FPS | [500,000](devices/iphone-14-safari-static-60-500000.png) | [150,000](devices/iphone-14-safari-dynamic-60-150000.png) | [150,000](devices/iphone-14-safari-dynamic-60-150000-b.png) |
| 30 FPS | [500,000](devices/iphone-14-safari-static-30-500000.png) | [300,000](devices/iphone-14-safari-dynamic-30-300000.png) | [300,000](devices/iphone-14-safari-dynamic-30-300000-b.png) |

Additional captures include the [static follow-up](devices/iphone-14-safari-static-60-225000.png) and the original 30 FPS animation at 200,000 in [pose A](devices/iphone-14-safari-dynamic-30-200000.png) and [pose B](devices/iphone-14-safari-dynamic-30-200000-b.png). All phone PNGs come directly from the canvas after the timed windows.
