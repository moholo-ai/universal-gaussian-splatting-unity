# Universal Gaussian Splatting for Unity 6

[Install and render your first scene](TUTORIAL.md) · [Download the demo](CANYON.md) · [C# player API](RUNTIME.md) · [Troubleshooting](TROUBLESHOOTING.md)

| Render a capture | Play an animation | Build a reader |
| --- | --- | --- |
| [![Quick Start knot](images/knot.png)](TUTORIAL.md#render-the-knot) | [![Orbit Dots](images/orbit.png)](TUTORIAL.md#animate-a-second-scene) | [![Beads heart](images/beads.png)](FORMAT-TUTORIAL.md) |
| [Set up a camera and draw 60,000 points](TUTORIAL.md) | [Scrub 120 poses with a slider](RUNTIME.md#connect-a-timeline) | [Turn 14 lines of data into a heart](FORMAT-TUTORIAL.md) |

These images came from a Unity 6000.3.8f1 Windows player using the **1.0.0-pre.3** base package, Built-in rendering, Direct3D 11 and High managed stripping. The last example uses a separate plugin created in the tutorial.

## Choose a path

| Goal | Where to start | Then try |
| --- | --- | --- |
| Learn in the Editor | [First project](TUTORIAL.md) | [Canyon scenes and controls](CANYON.md) |
| Use your own capture | [Format and delivery guide](SOURCES.md) | [Camera placement and cropping](RENDERING.md) |
| Animate a subject in a static scene | [Three-frame sequence](SOURCES.md#play-a-sequence) | [Background and actor ordering](RENDERING.md#mix-a-background-actor-glass-and-ui) |
| Load and switch data from C# | [Working controller](RUNTIME.md#a-working-controller) | [Events, ownership and counters](RUNTIME.md#open-and-own-a-source) |
| Stream a large environment | [SOG hierarchy and distance settings](SOURCES.md#stream-a-large-sog-scene) | [Memory planning](RENDERING.md#plan-for-memory) |
| Add a proprietary or open format | [Write a custom reader](FORMAT-TUTORIAL.md) | [Plugin API and lifecycle](PLUGINS.md) |
| Ship on a phone, headset or browser | [Build checklist](DEPLOYMENT.md) | [Native XR and WebXR](DEPLOYMENT.md#native-xr-webxr-and-passthrough) |
| Fix a problem | [Find the first failing step](TROUBLESHOOTING.md) | [Report a reproducible issue](TROUBLESHOOTING.md#report-a-reproducible-issue) |

## How the pieces fit

```mermaid
flowchart LR
    A["Imported asset"] --> P["Player"]
    B["Path, URL or bytes"] --> P
    P --> L["Loader registry"]
    L --> R["Built-in reader"]
    L --> X["Installed plugin"]
    R --> S["Gaussian source"]
    X --> S
    C["Source supplied by code"] --> S
    S --> F["Frame data"]
    F --> D["Packing and rendering"]
    D --> V["Camera views"]
```

**Import** creates an asset with the original bytes and metadata. **Open** selects a loader or accepts an existing source. **Playback** asks that source for poses. **Rendering** prepares data for the GPU and draws for the cameras in your scene. Some readers can pack directly. A streaming plugin can handle its own URL before the normal download path.

A format plugin usually implements only detection, loading and access to frames. It can live in a different repository and ship on its own release schedule. The base package supplies player controls and rendering.

## Version and API map

| Feature | Where to get it |
| --- | --- |
| Import, playback, masks, sequences, SOG streaming, plugin API 1 | [Base release 1.0.0-pre.3](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/tag/v1.0.0-pre.3) |
| Orbit Dots sample extension | [Matching example package](https://github.com/moholo-ai/universal-gaussian-splatting-unity/releases/download/v1.0.0-pre.3/co.moholo.splats.example-1.0.0-pre.3.tgz) |
| Position-only animation uploads | [Development checkout](PLUGINS.md#streaming-positions) |
| Interleaving selected transparent surfaces and world-space UI | [Development checkout](TRANSPARENCY.md) |

The checkout can contain features added after the release even when its package manifest shows the same version. Record the Git revision when reporting results. Use the [installation guide](TUTORIAL.md#install-the-package) to select a revision.

## Reference and measurements

- [Package manual](../Unity/co.moholo.universalgaussiansplatting/Documentation~/index.md) covers Inspector fields, render paths, masks, the quality governor and platform defaults.
- [Player](../Unity/co.moholo.universalgaussiansplatting/Runtime/Components/UniversalGaussianSplatting.cs) · [Renderer](../Unity/co.moholo.universalgaussiansplatting/Runtime/Rendering/UniversalGaussianRenderer.cs) · [Loader registry](../Unity/co.moholo.universalgaussiansplatting/Runtime/Core/SplatLoaderRegistry.cs) · [Source interfaces](../Unity/co.moholo.universalgaussiansplatting/Runtime/Core/IGaussianSource.cs)
- [Native device results](BENCHMARKS.md) · [WebXR and passthrough](WEBXR.md) · [Opening files and playing clips](FILES.md) · [Renderer comparisons](COMPARISON.md) · [Download counts as CSV](devices/capacity.csv)
- [Contribute and run tests](../CONTRIBUTING.md) · [Report a security issue](../SECURITY.md) · [MIT license](../LICENSE)
