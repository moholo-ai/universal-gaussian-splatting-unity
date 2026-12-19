# WebXR and passthrough measurements

## Immersive VR in a browser

Unity 6000.3.8f1 rendered the [same static and animated knot](BENCHMARKS.md) in an immersive WebXR session on each physical device. The counts are per scene. Both eyes see the same Gaussians.

| Device | Target | Pixels per eye | Highest static | Highest dynamic | Next tested count that missed, static / dynamic |
| --- | ---: | --- | ---: | ---: | --- |
| [Quest 3](devices/webxr-quest-3.csv) | 72 FPS | 1680 × 1760 | 50,000 | 25,000 | 60,000 / 30,000 |
| [Quest Pro](devices/webxr-quest-pro-full.csv) | 72 FPS | 1440 × 1584 | No pass | No pass | 1,000 minimum |
| [Quest Pro at 65% scale](devices/webxr-quest-pro.csv) | 72 FPS | 935 × 1029 | 40,000 | 15,000 | 50,000 / 20,000 |
| [Galaxy S24](devices/webxr-galaxy-s24.csv) | 60 FPS | 818 × 755 | No pass | No pass | 1,000 minimum |
| [Galaxy S24](devices/webxr-galaxy-s24.csv) | 30 FPS | 818 × 755 | ≥350,000 | ≥150,000 | Both grid ceilings |

**How to read the results.** The first pass uses three-second probes. Each reported count must pass three six-second windows with at least 98% of the target rate and no more than 2% of intervals above 1.5 frame budgets. Require two submissions for each application frame, zero new Unity errors and a fresh source pose every dynamic frame. The headset sessions requested and reported 72 Hz. The phone sessions ran uncapped and were evaluated against each timing threshold. On the S24, late frames prevented a 60 FPS pass even at the low end. Higher screen coverage can substantially change the results.

At 65% scale, the Quest Pro session briefly lost visibility during exploratory probes. The final confirmation windows ran after visibility returned. Captures are stereo WebGL layer readbacks after timing. Some reads encountered a pre-existing GL error flag before the copy. The readbacks below returned no error and produced visible content. The headset compositor and lens images are outside the scope of these checks.

The iPhone 14 running Safari 18.3 reported no WebXR support in the [WebXR samples capability test](https://immersive-web.github.io/webxr-samples/). Its single-view WebGL measurements belong in the mobile table.

| Device | Static | Dynamic |
| --- | --- | --- |
| Quest 3 | [50,000](devices/webxr-quest-3-static-72-50000.png) | 25,000 · [A](devices/webxr-quest-3-dynamic-72-25000.png) / [B](devices/webxr-quest-3-dynamic-72-25000-b.png) |
| Quest Pro | [40,000](devices/webxr-quest-pro-static-72-40000.png) | 15,000 · [A](devices/webxr-quest-pro-dynamic-72-15000.png) / [B](devices/webxr-quest-pro-dynamic-72-15000-b.png) |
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

At **1260 × 1320 per eye** the Quest 3 confirmed **350,000 static Gaussians at 72 FPS** with the Meta camera subsystem active in Unity OpenXR. This result uses fewer pixels than the native VR test. All 1,296 frames across the three accepted windows had a submission. The [left](devices/quest-3-mr-static-72-350000-left.png) and [right](devices/quest-3-mr-static-72-350000-right.png) app layers have transparent backgrounds.

The [initial sweep](devices/quest-3-mr-first.csv) reached the end of the static grid. The [higher sweep](devices/quest-3-mr-higher.csv) reached 507,000 in a short probe. No higher count completed three passing confirmations before we stopped the test as the headset heated up. The upper limit remains unresolved. We excluded all windows interrupted by focus loss. The initial dynamic sweep stopped without a confirmed count.
