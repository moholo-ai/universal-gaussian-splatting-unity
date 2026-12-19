# WebXR and passthrough measurements

## Immersive VR in a browser

Unity 6000.3.8f1 rendered the [same static and animated knot](BENCHMARKS.md) in an immersive WebXR session on each physical device. The counts are per scene. Both eyes see the same Gaussians.

| Device | Target | Pixels per eye | Highest static | Highest dynamic | Next tested count that missed, static / dynamic |
| --- | ---: | --- | ---: | ---: | --- |
| [Quest 3](devices/webxr-quest-3.csv) | 72 FPS | 1680 × 1760 | 50,000 | 25,000 | 60,000 / 30,000 |
| [Quest Pro at 65% scale](devices/webxr-quest-pro.csv) | 72 FPS | 935 × 1029 | 40,000 | 15,000 | 50,000 / 20,000 |
| [Galaxy S20 FE](devices/webxr-galaxy-s20-fe.csv) | 60 FPS | 809 × 755 | 130,000 | 15,000 | 150,000 / 20,000 |
| [Galaxy S20 FE](devices/webxr-galaxy-s20-fe.csv) | 30 FPS | 809 × 755 | 300,000 | 150,000† | 350,000 / dynamic grid ended |
| [Galaxy S26](devices/webxr-galaxy-s26.csv) | 30 FPS | 818 × 755 | 600,000 | 200,000 | 700,000 / 225,000 |
| [Galaxy S24](devices/webxr-galaxy-s24.csv) | 30 FPS | 818 × 755 | 350,000† | 150,000† | Both grid ceilings |

**†** marks the largest count tested. Only confirmed counts appear in the table.

**How to read the results.** The first pass uses three-second probes. Each reported count must pass three six-second windows with at least 98% of the target rate and no more than 2% of intervals above 1.5 frame budgets. Require two submissions for each application frame, zero new Unity errors and a fresh source pose every dynamic frame. The headset sessions requested and reported 72 Hz. The phone sessions ran uncapped and were evaluated against each timing threshold. Higher screen coverage can substantially change the results.

The Galaxy S26 used Chrome 159, an Adreno 840 and a 1638 × 756 WebXR layer. Chrome reported emulated position with separate eye origins. Each confirmed window had two draw submissions per frame. At 60 FPS the [raw trials](devices/webxr-galaxy-s26.csv) did not produce three qualifying windows at any tested count.

The Galaxy S20 FE ran Chrome 159 on an Adreno 650. A startup timer expired while waiting for permission. Timing began after the browser entered immersive VR and Unity reported two eye views. The browser reported emulated position and the two views had separate eye origins. Each confirmed window submitted two views per frame.

**S20 FE repeat.** The first 30 FPS run confirmed 150,000 dynamic Gaussians at the top of its grid. A [second run with a higher ceiling](devices/webxr-galaxy-s20-fe-repeat.csv) missed at 200,000 and 150,000. It confirmed 130,000 in three windows ([pose A](devices/webxr-galaxy-s20-fe-repeat-dynamic-30-130000.png) and [pose B](devices/webxr-galaxy-s20-fe-repeat-dynamic-30-130000-b.png)). Two setup attempts with AR cameras selected for VR produced no measurements. The repeat used the corrected VR cameras.

At 1,000 Gaussians, the [S24 browser](devices/webxr-galaxy-s24.csv) exceeded the 25 ms limit on 15 of 181 static intervals and 15 of 180 dynamic intervals. Both exceeded the 2% allowance at 60 FPS. The [full-resolution Quest Pro trials](devices/webxr-quest-pro-full.csv) also missed their timing criteria.

At 65% scale, the Quest Pro session briefly lost visibility during exploratory probes. The final confirmation windows ran after visibility returned. Captures are stereo WebGL layer readbacks after timing. Some reads encountered a pre-existing GL error flag before the copy. The readbacks below returned no error and produced visible content. The headset compositor and lens images are outside the scope of these checks.

The iPhone 14 running Safari 18.3 reported no WebXR support in the [WebXR samples capability test](https://immersive-web.github.io/webxr-samples/). Its single-view WebGL measurements belong in the mobile table.

| Device | Static | Dynamic |
| --- | --- | --- |
| Quest 3 | [50,000](devices/webxr-quest-3-static-72-50000.png) | 25,000 · [A](devices/webxr-quest-3-dynamic-72-25000.png) / [B](devices/webxr-quest-3-dynamic-72-25000-b.png) |
| Quest Pro | [40,000](devices/webxr-quest-pro-static-72-40000.png) | 15,000 · [A](devices/webxr-quest-pro-dynamic-72-15000.png) / [B](devices/webxr-quest-pro-dynamic-72-15000-b.png) |
| Galaxy S20 FE · 60 FPS | [130,000](devices/webxr-galaxy-s20-fe-static-60-130000.png) | 15,000 · [A](devices/webxr-galaxy-s20-fe-dynamic-60-15000.png) / [B](devices/webxr-galaxy-s20-fe-dynamic-60-15000-b.png) |
| Galaxy S20 FE · 30 FPS | [300,000](devices/webxr-galaxy-s20-fe-static-30-300000.png) | 150,000 · [A](devices/webxr-galaxy-s20-fe-dynamic-30-150000.png) / [B](devices/webxr-galaxy-s20-fe-dynamic-30-150000-b.png) |
| Galaxy S26 · 30 FPS | [600,000](devices/webxr-galaxy-s26-static-30-600000.png) | 200,000 · [A](devices/webxr-galaxy-s26-dynamic-30-200000.png) / [B](devices/webxr-galaxy-s26-dynamic-30-200000-b.png) |
| Galaxy S24 | [350,000](devices/webxr-galaxy-s24-static-30-350000.png) | 150,000 · [A](devices/webxr-galaxy-s24-dynamic-30-150000.png) / [B](devices/webxr-galaxy-s24-dynamic-30-150000-b.png) |

## Quest 3 passthrough

The wearer saw the virtual objects over the room in native Unity and WebXR. The browser dancer disappeared intermittently. **WebXR passthrough failed visual verification.** A sampled recording can miss brief disappearances. These videos show the application layer over black to keep the room private.

| Runtime | Static | Dynamic | Visual result |
| --- | ---: | ---: | --- |
| [Unity OpenXR](devices/quest-3-native-passthrough.csv) | 60,000 | 33,200 | [Visible in passthrough](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/quest-3-unity-ar.mp4) |
| [WebXR immersive AR](devices/quest-3-webxr-passthrough.csv) | 60,000 | 33,200 | [Intermittent disappearance reported](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/quest-3-webxr-ar.mp4) |

The table above is a visual check with two fixed workloads. The first item in each CSV is a turning knot. The second is the SPLAT sequence at 30 poses per second. Each workload has three four-second windows. Native Unity submitted the dancer on every measured frame and advanced 361 poses. The native static test started before the display was ready and missed submissions in the first two windows. The runtime also logged a missing optional space-discovery function. The browser ran at 1092 × 1144 per eye in alpha-blend mode. It submitted both eyes but missed the late-frame threshold in all three dynamic windows. We have no evidence that timing alone explains the disappearance.

The native clip ends when the object leaves the captured view. The browser clip samples 33 frames for each object after timing. Both clips contain only the virtual objects.

### Native passthrough capacity

On Quest 3, Unity OpenXR used 1260 × 1320 per eye with the Meta camera subsystem running. This test draws fewer pixels than the full-resolution VR test. The count represents the entire scene seen by both eyes. These are the highest confirmed short runs on this grid.

| Workload | Target | Confirmed count | Left eye | Right eye |
| --- | ---: | ---: | --- | --- |
| [Static](devices/quest-3-mr-static.csv) | 72 FPS | 500,000 | [View](devices/quest-3-mr-static-72-500000-left.png) | [View](devices/quest-3-mr-static-72-500000-right.png) |
| [Dynamic](devices/quest-3-mr-dynamic.csv) | 72 FPS | 220,000 | [A](devices/quest-3-mr-dynamic-72-220000-left.png) / [B](devices/quest-3-mr-dynamic-72-220000-b-left.png) | [A](devices/quest-3-mr-dynamic-72-220000-right.png) / [B](devices/quest-3-mr-dynamic-72-220000-b-right.png) |

**Static.** The [first sweep](devices/quest-3-mr-first.csv) reached 350,000 ([left](devices/quest-3-mr-static-72-350000-left.png), [right](devices/quest-3-mr-static-72-350000-right.png)). A [longer search](devices/quest-3-mr-higher.csv) reached 507,000 in a three-second probe but could not confirm it. We stopped as the device heated up. After cooling, 500,000 passed three six-second windows with 1,285 submissions. The 510,000 probe missed. We excluded and retried three interrupted confirmations. The higher count is a short-run result. The long search also missed at 500,000, so this result does not establish sustained capacity.

**Dynamic.** The [short probes](devices/quest-3-mr-dynamic-probes.csv) reached 240,000. That count missed a confirmation. The 235,000 probe did not complete all confirmation windows before the temperature stop. At 220,000, the first two valid confirmations passed. The temperature stop ended that session. After cooling, the same workload passed the remaining six-second window. The CSV identifies both launches. The exact limit between these counts remains open.
