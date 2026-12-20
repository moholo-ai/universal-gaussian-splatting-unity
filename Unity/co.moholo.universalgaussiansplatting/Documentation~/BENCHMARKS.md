# Measuring Gaussian capacity on a device

The benchmark asks how many degree-zero Gaussians a device can load and draw at the target frame rate while the view changes. Every scene uses the same procedural knot. A room scan with different depth, splat sizes, overlap, clipping, transparency or spherical harmonics can have a different limit.

## Device coverage

| Device | Application FPS target | Static and dynamic coverage |
| --- | --- | --- |
| Quest 3 | 72 | Native multiview measurements below |
| Quest Pro | 72 | Native multiview measurements at two resolutions below |
| RTX 4090 | 60 | Native Direct3D 11, [file playback](FILES.md) and [renderer comparison](COMPARISON.md) |
| RTX 3080 | 60 | [Native Direct3D 11 and position streaming](#windows-on-rtx-3080) and [renderer comparison](COMPARISON.md) |
| Galaxy S20 FE | 30 and 60 | Native Vulkan, [file playback](FILES.md) and [WebXR](WEBXR.md) |
| Galaxy S26 | 30 and 60 | Native Vulkan, [file playback](FILES.md) and [WebXR](WEBXR.md) |
| Galaxy S24 | 30 and 60 | Native Vulkan, [file playback](FILES.md) and [WebXR](WEBXR.md) |
| iPhone 14 | 30 and 60 | Safari WebGL 2 at 960 × 540 |

For phones, test the two targets separately at the same resolution. Do not extrapolate a 30 FPS count by doubling a 60 FPS result.

The Quest results use native Unity players. The Safari results use a single WebGL canvas. See [WebXR and passthrough](WEBXR.md) for the separate browser and mixed reality tests.

## Workloads

- **Static** keeps all Gaussian attributes fixed. The whole knot turns through ±22° so the renderer must update the view and depth order.
- **Dynamic** uses the same turn plus a deformation of every Gaussian center. A memory-backed source cycles through 16 precomputed shapes. On every Unity frame the test requests the next frame through the player's public seek API. The timed work includes packing, uploads, sorting and rendering. It excludes file I/O, network traffic and codec decoding. Each measured interval must advance the player's source frame.
- Start with the 60,000-splat Quick Start knot. Visit source indices in steps of 32,749 modulo 60,000. Beyond the first pass, jitter the centers independently by up to 0.0175 scene units per axis using seed 113. Multiply radii by the square root of 60,000 divided by the new count to keep approximate surface coverage comparable.
- Use Unity 6000.3.8f1, Built-in rendering, no MSAA, the default sort selection and the free base package 1.0.0-pre.2. On Quest, use an ARM64 IL2CPP player with Vulkan and single-pass multiview. Verify that a running XR display reports 72 Hz and the camera is stereo. Record eye resolution separately for each headset. The two eyes draw the same scene, so the count is per scene.

## Timing

In the README, † marks the largest count tested on that grid. For SplatVFX, it marks the [graph capacity](COMPARISON.md#capacity-at-60-fps).

Allow at least 1.25 seconds to warm up at each count. A binary search over a fixed list uses three-second probes. A candidate must then pass three separate six-second windows on Quest. An interruption invalidates that window. Retry it after the headset wakes. If a confirmation misses the target, step down and repeat.

Measure elapsed time with Unity's unscaled real-time clock across consecutive player frames. The CSV records actual frame count divided by elapsed time. Tables show target rates and the highest passing counts. The target allows 2% timing tolerance and at most 2% of intervals longer than 1.5 frame budgets. At 72 Hz a late interval exceeds 20.83 ms. Require a renderer submission for every frame, zero new Unity errors and, for dynamic tests, at least one source frame change per rendered frame. Do not use the display's refresh rate as the measured rate. These measurements cover application frames. They cannot diagnose headset compositor reprojection or guarantee long-session thermal performance.

The next higher tested count is a short probe or failed confirmation. The bound applies only to this workload and search grid. Image readback and PNG encoding happen outside the timing windows. The native headset captures show the eye render targets before lens distortion. Static and two dynamic poses allow a visual check that the renderer drew the scene and deformation changed it.

## Measurements

### Quest 3 at 72 Hz

Tested with base 1.0.0-pre.2 on Android 14, Adreno 740, Unity 6000.3.8f1 and Oculus XR Plugin 4.5.2. The display reported 72 Hz at 2016 × 1760 per eye. The renderer selected CPU counting sort and the GPU view pass. Each count below is the number loaded into the renderer. Visible fragments depend on culling and overlap.

#### Search in steps of 1,000

| Workload | Highest confirmed count | Next count that missed |
| --- | ---: | ---: |
| Static | 210,000 | 211,000 |
| Dynamic | 202,000 | 203,000 |

The camera and resolution stayed the same as in the earlier tests. All three accepted windows advanced the dynamic source on every frame, for 1,281 changes in total. Interrupted windows were retried. The headset can lose focus when idle. The [full run](devices/quest-3-max.csv) includes interruptions and failed confirmations.

| Capture | Left eye | Right eye |
| --- | --- | --- |
| Static | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-max-static-72-210000-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-max-static-72-210000-right.png) |
| Dynamic A | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-max-dynamic-72-202000-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-max-dynamic-72-202000-right.png) |
| Dynamic B | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-max-dynamic-72-202000-b-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-max-dynamic-72-202000-b-right.png) |

#### Finer search in steps of 5,000

The second search narrowed the interval around the initial limits with the same released package. Each row shows three separate confirmations and the next higher count that missed at least one threshold.

| Workload | Highest confirmed count | Next count that missed |
| --- | ---: | ---: |
| Static | 210,000 | 215,000 |
| Dynamic | 190,000 | 195,000 |

[Download the finer search as CSV](devices/quest-3-fine.csv). The source advanced on all 1,278 dynamic frames at the confirmed count.

| Pose | Left eye | Right eye |
| --- | --- | --- |
| Static | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-fine-static-72-210000-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-fine-static-72-210000-right.png) |
| Dynamic A | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-fine-dynamic-72-190000-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-fine-dynamic-72-190000-right.png) |
| Dynamic B | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-fine-dynamic-72-190000-b-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-fine-dynamic-72-190000-b-right.png) |

#### Initial search in steps of 25,000 near the limit

| Workload | Highest confirmed count | Next count that missed |
| --- | ---: | ---: |
| Static | 200,000 | 225,000 |
| Dynamic | 175,000 | 200,000 |

[Download uninterrupted trials as CSV](devices/quest-3.csv). A few attempts were interrupted by headset sleep. The test discarded those attempts and repeated the same count. The aggregate rate divides total application frames by the total duration of the three confirmations. The player reported 1,296 source changes across 1,296 dynamic frames.

| Pose | Left eye | Right eye |
| --- | --- | --- |
| Static | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-static-72-200000-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-static-72-200000-right.png) |
| Dynamic A | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-dynamic-72-175000-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-dynamic-72-175000-right.png) |
| Dynamic B | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-dynamic-72-175000-b-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-3-dynamic-72-175000-b-right.png) |

The static left-eye readback contains an extra colored patch along the right edge. The original PNG is retained for inspection. The right-eye capture and both animated pairs are clear. Both animation poses were captured with the same object orientation so the deformation can be inspected independently of the turn.

#### Repeating the test after an animation fix

A separate Android test found that seeking with a fixed camera could reuse a stale GPU view. After adding the frame data version to the view cache key, all 35 playback and rendering checks passed on Quest 3. The [repeat sweep on that development build](devices/quest-3-repeat.csv) confirmed 200,000 static and 175,000 dynamic on the same count grid.

The edge fragment appeared intermittently on both static and dynamic frames during follow-up tests. Both a blit and a direct texture copy showed the fragment on the same frame. Its visibility through the headset lenses remains unverified.

### Quest Pro at 72 Hz

The Quest Pro ran Android 14 on an Adreno 650. The first search used the same Unity player and scene as the initial Quest 3 search. At the default 1920 × 1584 per eye, **no tested count met the target**, including the 1,000-Gaussian minimum. The sample scales up the remaining splats as the count falls, keeping coverage high. A separate 25,000-Gaussian check at that resolution also missed both targets. See [full-resolution trials](devices/quest-pro-full.csv).

Setting Unity's `XRSettings.eyeTextureResolutionScale` to 0.75 gave **1440 × 1200 per eye**. The test waited 120 frames after the resolution change, checked the display rate again and used the same acceptance criteria. The search used steps of 2,500 near the limit.

| Workload | Highest confirmed count | Next count that missed |
| --- | ---: | ---: |
| Static | 30,000 | 32,500 |
| Dynamic | 25,000 | 27,500 |

[Download reduced-resolution trials](devices/quest-pro-s75.csv). All 1,293 dynamic frames advanced the source. These results apply to the indicated eye texture size. The two headsets rendered different numbers of pixels.

| Pose | Left eye | Right eye |
| --- | --- | --- |
| Static | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-pro-s75-static-72-30000-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-pro-s75-static-72-30000-right.png) |
| Dynamic A | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-pro-s75-dynamic-72-25000-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-pro-s75-dynamic-72-25000-right.png) |
| Dynamic B | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-pro-s75-dynamic-72-25000-b-left.png) | [Full size](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/quest-pro-s75-dynamic-72-25000-b-right.png) |

### Windows on RTX 4090

The Unity 6000.3.8f1 standalone player rendered to a 1920 × 1080 offscreen target on Windows using Direct3D 11 and GPU radix sorting. Unity reported the GPU view pass active for the large static scenes and inactive for the dynamic counts. The player ran uncapped with VSync off. The 60 FPS target applies to application throughput and frame timing. Each count ran for 15 seconds after warm-up. The search used steps of 1,000,000 static and 250,000 dynamic Gaussians, then refined the dynamic search in steps of 50,000.

| Target | Static | Dynamic | Next miss, static / dynamic |
| --- | ---: | ---: | ---: |
| 60 FPS | [43,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/rtx-4090-static-60-43000000.png) | 1,650,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/rtx-4090-dynamic-60-1650000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/rtx-4090-dynamic-60-1650000-b.png) | 44,000,000 / 1,700,000 |

[Raw measurements](devices/rtx-4090.csv) · [File playback](FILES.md) · [Separate comparison in Vulkan](COMPARISON.md)

### Position streaming on RTX 4090

The same Unity 6000.3.8f1 development build ran the full-frame player and the [position-only source](PLUGINS.md#streaming-positions) at 1920 × 1080 on Direct3D 11. Each used the same 16 precomputed poses and the same camera. Every frame changed all Gaussian centers via the public player seek API. All other attributes stayed fixed. Timing includes GPU uploads, sorting and rendering. The [file tests](FILES.md) cover disk reads and decoding separately.

| UGS source | Target | Highest confirmed | Next tested count that missed |
| --- | ---: | ---: | ---: |
| Full frame | 60 FPS | 1,650,000 | 1,700,000 |
| Positions only | 60 FPS | 4,000,000 | 4,250,000 |

At 4,000,000 Gaussians, the position stream submitted 903 frames in 15 seconds with zero late intervals. Full uploads submitted 400. Both paths produced identical RGB pixels for [pose A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/rtx-4090-positions-60-4000000.png) and [pose B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/rtx-4090-positions-60-4000000-b.png). The two poses differed visibly. The [raw trials](devices/rtx-4090-positions.csv) use `stream=True` for position streaming. The `decode` column records mean worker time in milliseconds for frame preparation.

For this degree-zero scene the upload falls from 40 to 12 bytes per Gaussian after the first frame. UGS reuses immutable attributes and caches bounds for repeated position arrays. It expands XYZ on the GPU. Direct3D 11 rotates three upload buffers to avoid writing to an in-flight buffer. At 4,000,000 Gaussians those buffers and the extra float texture require about 208 MB in total. A stream with changing appearance or topology still needs full uploads.

This separate capture shows 48 successive poses at 4,000,000 Gaussians. The GIF plays at 20 frames per second.

![Four million animated Gaussians using UGS position streaming on RTX 4090](https://raw.githubusercontent.com/moholo-ai/universal-gaussian-splatting-unity/main/docs/devices/rtx-4090-positions-4000000.gif)

### Windows on RTX 3080

The same development build used for the RTX 4090 position tests ran in Unity 6000.3.8f1 with Built-in rendering, Direct3D 11 and a 1920 × 1080 offscreen target. Each count ran for 15 seconds after warm-up. A separate compute job shared the GPU. These counts describe that workload and may be lower than the limits on an idle GPU.

| Workload | Target | Highest confirmed count and captures | Next count that missed |
| --- | ---: | ---: | ---: |
| Static | 60 FPS | [12,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/rtx-3080-static-60-12000000.png) | 13,000,000 |
| Dynamic · full frame | 60 FPS | 800,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/rtx-3080-dynamic-60-800000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/rtx-3080-dynamic-60-800000-b.png) | 850,000 |
| Dynamic · positions only | 60 FPS | 1,750,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/rtx-3080-positions-60-1750000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/rtx-3080-positions-60-1750000-b.png) | 2,000,000 |

[Raw measurements](devices/rtx-3080.csv) · [Position streaming](PLUGINS.md#streaming-positions) · [Separate URP comparison](COMPARISON.md#capacity-at-60-fps)

### Galaxy S20 FE on Android

The SM-G780G ran Android 13 on an Adreno 650. The ARM64 Vulkan player used a single 2400 × 1080 view, CPU counting sort and the GPU view pass. As on iPhone, a passing probe needed a 15-second confirmation. See the [search and confirmation windows](devices/galaxy-s20-fe.csv) and [separate file tests](FILES.md).

| Target | Static | Dynamic | First higher count that missed, static / dynamic |
| --- | --- | --- | --- |
| 60 FPS | [310,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s20-fe-fine-static-60-310000.png) | 265,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s20-fe-fine-dynamic-60-265000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s20-fe-fine-dynamic-60-265000-b.png) | 315,000 / 270,000 |
| 30 FPS | [1,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s20-fe-higher-static-30-1000000.png) | 375,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s20-fe-higher-dynamic-30-375000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s20-fe-higher-dynamic-30-375000-b.png) | 1,025,000 / 400,000 |

The first 60 FPS run confirmed [300,000 static](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s20-fe-static-60-300000.png) and 250,000 dynamic ([A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s20-fe-dynamic-60-250000.png) and [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s20-fe-dynamic-60-250000-b.png)). A [finer search](devices/galaxy-s20-fe-fine.csv) in steps of 5,000 confirmed 310,000 static and 265,000 dynamic. The animation advanced on all 884 measured frames.

The first 30 FPS run reached its dynamic ceiling of 300,000. An [extended search](devices/galaxy-s20-fe-higher.csv) in steps of 25,000 confirmed 375,000 with a new pose on all 443 measured frames. Short probes passed as high as 475,000. Those higher counts missed the 15-second confirmation.

See [WebXR](WEBXR.md) for browser tests.

### Galaxy S26

The SM-S942U used Unity 6000.3.8f1, Vulkan, an Adreno 840 and a 2340 × 1080 view. Each count in the extended search ran for 15 seconds in a fresh launch, after warm-up. The phone cooled between trials whenever the battery reading exceeded 41 °C. The figures describe short runs. [Raw measurements](devices/galaxy-s26.csv) · [File playback](FILES.md) · [WebXR](WEBXR.md)

| Target | Static | Dynamic | Next miss, static / dynamic |
| --- | ---: | ---: | ---: |
| 60 FPS | [3,200,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s26-static-60-3200000.png) | 550,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s26-dynamic-60-550000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s26-dynamic-60-550000-b.png) | 3,300,000 / 600,000 |
| 30 FPS | [7,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s26-static-30-7000000.png) | 1,100,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s26-dynamic-30-1100000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s26-dynamic-30-1100000-b.png) | 7,200,000 / 1,150,000 |

In the initial continuous test, 2,000,000 static Gaussians passed a three-second probe at 60 FPS but missed over 15 seconds. The warm phone confirmed 1,500,000. We stopped that sweep after the 60 FPS static test. The table uses the separate launches marked `restart` in the CSV.

### Galaxy S24

The SM-S921U1 ran Unity 6000.3.8f1 with Vulkan on an Adreno 750 at 2340 × 1080. Each count in the extended search used a fresh launch and a 15-second measurement after warm-up. The first run passed 2,000,000 static at 60 FPS. A warm repeat missed that count. The table gives the highest confirmed result across runs. [Raw measurements](devices/galaxy-s24.csv) · [File playback](FILES.md) · [WebXR](WEBXR.md)

| Target | Static | Dynamic | Next miss, static / dynamic |
| --- | ---: | ---: | ---: |
| 60 FPS | [2,000,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s24-static-60-2000000.png) | 350,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s24-dynamic-60-350000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s24-dynamic-60-350000-b.png) | 2,300,000 / 450,000 |
| 30 FPS | [2,600,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s24-static-30-2600000.png) | 300,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s24-dynamic-30-300000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/galaxy-s24-dynamic-30-300000-b.png) | 2,800,000 / grid ceiling |

### iPhone 14 in Safari

The iPhone 14 ran iOS 18.3.1 and Safari 18.3. Unity WebGL 2 drew a single 960 × 540 canvas with CPU counting sort, no MSAA and the GPU view pass off. The scene was 5.4 units in front of a camera with a 48° vertical field of view. The device used the same resampling, animation and timing thresholds as the headsets. Each candidate needed one continuous 15-second confirmation at the requested rate. These figures describe an in-memory animation in Safari. They do not measure native Metal performance.

#### Search in steps of 10,000

The new [grid search](devices/iphone-14-grid.csv) increased the static ceiling to 1,200,000 and the dynamic ceiling to 450,000. Each accepted count held for 15 seconds. A higher count missed in each search. The original 60 FPS dynamic run reached 150,000. This repeat reached 140,000.

| Target | Static | Next miss | Dynamic | Next miss |
| --- | ---: | ---: | ---: | ---: |
| 60 FPS | [530,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-grid-static-60-530000.png) | 540,000 | 140,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-grid-dynamic-60-140000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-grid-dynamic-60-140000-b.png) | 150,000 |
| 30 FPS | [930,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-grid-static-30-930000.png) | 940,000 | 360,000 · [A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-grid-dynamic-30-360000.png) / [B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-grid-dynamic-30-360000-b.png) | 370,000 |

#### Earlier trials

| Target | Workload | Count | 95th percentile | Late intervals | Higher test |
| ---: | --- | ---: | ---: | ---: | --- |
| 60 | Static | 500,000 | 18 ms | 0 / 895 | 600,000 in the follow-up |
| 60 | Dynamic | 150,000 | 17 ms | 0 / 900 | 175,000 |
| 30 | Static | 500,000 | 34 ms | 0 / 450 | 600,000 in the follow-up |
| 30 | Dynamic | 300,000 | 34 ms | 4 / 448 | 350,000 |

[Download the Safari trial records](devices/iphone-14-safari.csv). The first search capped static at 500,000 and dynamic at 200,000. The dynamic test advanced the source on all 900 measured frames at 60 FPS. At 30 FPS the first sweep passed 200,000. A separate extended sweep passed 300,000 with all 448 source changes recorded.

**Static repeatability.** The first search reached its static ceiling. The extended static search lost some telemetry, so its CSV entries are partial. It confirmed 225,000 after 250,000 missed the late-frame criterion. At 30 FPS the follow-up missed the timing threshold at 500,000. It did not return a final passing count for 30 FPS. The later search above exceeded the original ceiling. No run establishes sustained thermal performance.

| Target | Static | Dynamic · pose A | Dynamic · pose B |
| --- | --- | --- | --- |
| 60 FPS | [500,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-safari-static-60-500000.png) | [150,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-safari-dynamic-60-150000.png) | [150,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-safari-dynamic-60-150000-b.png) |
| 30 FPS | [500,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-safari-static-30-500000.png) | [300,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-safari-dynamic-30-300000.png) | [300,000](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-safari-dynamic-30-300000-b.png) |

Additional captures include the [static follow-up](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-safari-static-60-225000.png) and the original 30 FPS animation at 200,000 in [pose A](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-safari-dynamic-30-200000.png) and [pose B](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/devices/iphone-14-safari-dynamic-30-200000-b.png). All phone PNGs come directly from the canvas after the timed windows.
