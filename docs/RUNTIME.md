[Documentation](README.md) / Scripting

# Control a splat player from C#

The player owns a Gaussian source and a renderer. One component can switch between a still and an animation. Use two components for a fixed environment and an independently moving subject.

## A working controller

Create `Assets/CaptureControl.cs`. Paste this class into the file and attach it to an **empty** GameObject. It creates its own player in `Awake`. Assign the Quick Start `knot.splat` to **Capture**, or leave **Capture** empty and enter a [path or URL](SOURCES.md) in **Location**. Save the scene and enter Play Mode.

```csharp
using UnityEngine;
using Moholo.UniversalGaussianSplatting;
using Viewer = Moholo.UniversalGaussianSplatting.UniversalGaussianSplatting;

public sealed class CaptureControl : MonoBehaviour
{
    public GaussianSplatAsset capture;
    public string location;
    Viewer player;

    void Awake()
    {
        player = gameObject.AddComponent<Viewer>();
        player.autoPlay = false;
        player.onOpened.AddListener(Ready);
        player.onError.AddListener(Report);
    }

    void Start()
    {
        if (capture != null) player.Open(capture);
        else LoadPath(location);
    }

    public void LoadPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            Debug.LogWarning("Assign a capture or enter a location.", this);
            return;
        }
        player.asset = null;
        player.Open(path);
    }

    void Ready()
    {
        var info = player.Info;
        Debug.Log($"{info.Format} | {player.Count} Gaussians | frames={info.FrameCount}", this);
        if (info.IsAnimated) player.Play();
    }

    public void Scrub(float fraction)
    {
        var info = player.Info;
        if (info == null || !info.IsAnimated || info.FrameRate <= 0) return;
        player.Pause();
        int index = Mathf.RoundToInt(Mathf.Clamp01(fraction) * (info.FrameCount - 1));
        player.Seek((index + 0.5) / info.FrameRate);
    }

    public void Resume() => player.Play();
    public void Rewind() => player.Stop();
    public void Unload() => player.Close();

    void Report(string message) => Debug.LogError(message, this);

    void OnDestroy()
    {
        if (player == null) return;
        player.onOpened.RemoveListener(Ready);
        player.onError.RemoveListener(Report);
    }
}
```

**Checkpoint.** The Console should include `60000 Gaussians | frames=1` for the knot. For a timeline, try the [Orbit Dots exercise](TUTORIAL.md#animate-a-second-scene) with its asset assigned instead. It reports 120 frames. Disable any other instance drawing the same asset.

### Connect a timeline

1. In a project with Unity UI, add a Slider with Minimum 0 and Maximum 1. Connect **On Value Changed** to the controller's **dynamic float** `Scrub` method.
2. Connect three Button clicks to `Resume`, `Rewind` and `Unload`. Test the two ends and middle of the slider. The ring has frames 0 through 119.
3. Scrubbing pauses playback. The script seeks to the middle of a frame interval to avoid rounding onto a neighboring frame. At slider value 1 it selects the final frame. Seeking to the full duration could wrap a looping clip.
4. If you also move the slider from code to follow playback, use `SetValueWithoutNotify` so that updating the display does not trigger another pause.

If you already have a configured player, reference it in a serialized field instead of calling `AddComponent`. Disable **Open On Enable** before entering Play Mode when the script owns loading. Install listeners before calling `Open`, including for local data that can finish quickly.

## Open and own a source

| Call | Input and lifetime |
| --- | --- |
| `Open(GaussianSplatAsset)` | Uses the imported bytes. The asset becomes the preferred input for `Reopen()`. |
| `Open(string)` | Accepts a path, StreamingAssets-relative name or URL. Clear `asset` when switching permanently from an imported asset. |
| `Open(string fileName, byte[] data)` | Supplies a single file in memory. Keep the real suffix, especially for headerless SPLAT. Treat the array as immutable while in use. |
| `Open(IGaussianSource)` | Transfers ownership of an independently created source. Avoid sharing one disposable source between players. |
| `Reopen()` | Uses the assigned asset first, otherwise the stored path. Supply transient bytes or a custom source again yourself. |
| `Close()` | Disposes the current source, clears rendering data and resets playback counters. Configured asset and path fields remain available. |

`Open` replaces the previous source. If the new file fails, the old scene has already been cleared. For a seamless swap, load into a second player, wait for `onOpened` and then retire the first. Budget for both sets of buffers during the handoff. Call player methods from Unity's main thread. Readers can work on background threads where supported.

### Status and callbacks

| Status | What to do |
| --- | --- |
| `Idle` | No open source. Call `Open` or `Reopen`. |
| `Loading` | Keep the UI responsive. Wait for a callback before inspecting metadata. |
| `Ready` | A still or the initial pose is ready. A clip with autoplay disabled starts here. |
| `Playing` | Time advances. `Pause()` holds the current position. |
| `Paused` | `Seek(seconds)` requests a pose. `Play()` resumes and `Stop()` rewinds. |
| `Error` | Read `Error` or the message passed to `onError`. Correct the input and open again. |

Use `onStatusChanged` for state UI. `onOpened` runs after the initial data is prepared and the player enters Ready or Playing. A camera may still need to render a frame. Wait until the end of a rendered frame before reading back an image. `Info` and `Source` can be null. The player retains ownership of `Source`.

### Inspect a file without a scene

This synchronous helper works in an editor tool or a .NET host with the core readers. Call it on a file the process can read. Run slow I/O away from the Unity frame loop. Install a custom loader before the call if needed.

```csharp
using Moholo.UniversalGaussianSplatting;

public static class CaptureInfo
{
    public static string Describe(string path)
    {
        var limits = new SplatLoadOptions { MaxSplats = 2_000_000, MaxShDegree = 0 };
        using (var source = SplatLoaderRegistry.Open(path, limits))
        {
            var first = source.OpenFrame(0);
            return $"{source.Info.Format} | {first.Count} points | frames={source.Info.FrameCount}";
        }
    }
}
```

Here the caller disposes the source. `MaxSplats` is a rejection limit. Lowering it does not sample or crop a scene. A loader can report `SplatFormatException` on open or when a later frame is read.

## Read the counters

| Property | Interpretation |
| --- | --- |
| `Info.FrameRate`, `Info.FrameCount`, `Info.Duration` | Source cadence, frame count and duration in seconds. Check `IsAnimated` before treating the source as a timeline. |
| `Count`, `Frame`, `Time` | Current renderer count, zero-based displayed frame and player time in seconds. The clock can advance ahead of the displayed pose. |
| `FramesShown`, `FramesDropped` | Playback counters. Compare deltas over the same interval as the application frame count. |
| `FramesDecoded`, `FramesDiscarded`, `FrameDecodeMs` | Work done ahead of playback, discarded results and mean frame preparation time. Worker time can overlap drawing. |
| `Bytes`, `LoadMilliseconds` | Loader measurements where available. Time the entire request separately for download or first-visible-frame latency. |
| `Renderer.ActiveSortMode`, `Renderer.ViewPassActive` | Which rendering paths are active. Record these after drawing. |
| `Renderer.SubmitCount`, `Renderer.SortCount` | Submissions and sorts since renderer initialization or reset. Multiple eyes or cameras can submit during one Unity frame. |
| `StreamProgress` | Progress for the requested view. The value can change as the camera moves. |

On handheld devices, `SplatClipFrameRate.Mode` defaults to `Handheld`. Animated playback can temporarily adjust `Application.targetFrameRate` to the clip cadence, with a default minimum of 30 and respect for a lower application limit. A player with `needsDisplayRate = true` opts out of that cap while playing. If an external clock drives audio or network playback, decide which clock owns synchronization. Pause and seek from that clock when you need explicit control.

[Player implementation](../Unity/co.moholo.universalgaussiansplatting/Runtime/Components/UniversalGaussianSplatting.cs) · [Frame pacing](../Unity/co.moholo.universalgaussiansplatting/Runtime/Components/SplatClipFrameRate.cs) · [Tune a scene](RENDERING.md)
