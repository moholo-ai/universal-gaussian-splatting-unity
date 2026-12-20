[Documentation](README.md) / [Plugin API](PLUGINS.md) / Format tutorial

# Write a file format plugin

Build a Unity package that reads colored points from a text file. First prove the generated package can animate a ring. Then replace the generator's parser with a real reader. The same scene, importer and player will display the new data. You can keep the reader in a separate repository.

**You need** Unity 6, the [base package](TUTORIAL.md#install-the-package) installed directly in your project, Python 3.9+ and a checkout of this repository. This tutorial uses plugin API 1 and `1.0.0-pre.3`. No native toolchain or changes to the base package are required.

## 1. Generate a working control

In a terminal at the repository root, run

```sh
python3 tools/new_plugin.py com.example.beads beadpts ../my-plugins
```

On Windows, `py -3` can replace `python3`. Choose an empty destination. The generator refuses to overwrite a package. Use these exact example names for the walkthrough. For a product, choose a package ID you control and an unused extension before generating.

| Generated file | Purpose |
| --- | --- |
| `com.example.beads/package.json` | Package name, version and base dependency |
| `Runtime/DotsPlugin.cs` | Registration, byte detection, parsing and the starter's animated source |
| `Editor/DotsImporter.cs` | Connects the file extension to the Project window |
| Runtime and Editor `.asmdef` files | Keep player code independent of UnityEditor |
| `.meta` files and `LICENSE` | Preserve asset identities and the template's MIT notice |

1. In Unity Package Manager, choose **Install package from disk**. Select `../my-plugins/com.example.beads/package.json` relative to the repository root. Keep this folder in place while your project references it.
2. Create `Assets/control.beadpts` as plain UTF-8 without a byte order mark. Its entire contents should be `BEADPTS 512`. Check that your text editor did not append `.txt`.
3. Select the imported asset and click **Add to Active Scene**. Use an empty scene with a camera at `(0, 0, -5)`, rotation `(0, 0, 0)` and a 45° vertical field of view.
4. Press Play. Expect a rippling, multicolored ring with 512 points. In **Diagnostics**, find `BEADPTS Splats`, `com.example.beads` and version `0.1.0`. The starter generates 120 frames at 30 FPS.

If the ring fails, fix installation before writing a reader. Check the first compiler error, the package dependency and the importer on the file. Stop Play Mode. Remove the control object from the scene and move `control.beadpts` outside `Assets`. Its contents belong to the old parser.

## 2. Define the file

The new format starts with `BEADPTS 1` and a newline. Each remaining nonempty line stores seven decimal integers separated by spaces or tabs. Positions and radius are in millimetres. Positive X points right, positive Y points down and positive Z points forward. Each color channel is in 0–255. The loader converts millimetres to scene units at 1,000 mm per unit.

| x | y | z | radius | red | green | blue |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| -600 | -450 | 0 | 100 | 255 | 80 | 40 |

This is one orange point left of and above the origin. Each point uses the same positive scale on all axes, an identity quaternion and opacity 1. The file holds one frame. It has a 64 KiB limit, at most 1,024 points, coordinates within ±32,000 mm and radii of 1–1,000 mm. These are tutorial design choices.

## 3. Implement detection and loading

Edit **the generated** `Runtime/DotsPlugin.cs`. Keep its namespace, using directives, `AlwaysLinkAssembly` attribute, registration method and metadata. Change `const string Signature = "BEADPTS ";` to `const string Signature = "BEADPTS 1";`. The existing `Probe` checks this prefix. It can succeed on a truncated file, so the reader must validate the entire first line again.

Replace only the `Load` method inside `DotsPlugin` with the following. The generated `OrbitSource` class is now unused and can stay in the file.

```csharp
public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
{
    const int limit = 65536;
    if (storage is ISplatStreamStorage stream && stream.MainLength > limit)
        throw new SplatFormatException("Beads file exceeds 64 KiB.");
    byte[] data = storage.ReadMain();
    if (data == null || data.Length > limit)
        throw new SplatFormatException("Missing or oversized Beads file.");

    string[] lines = Encoding.ASCII.GetString(data).Replace("\r\n", "\n")
        .TrimEnd('\n').Split('\n');
    if (lines[0] != Signature)
        throw new SplatFormatException("Expected BEADPTS 1 on the first line.");

    int count = 0;
    for (int i = 1; i < lines.Length; i++)
        if (!string.IsNullOrWhiteSpace(lines[i])) count++;
    if (count == 0 || count > Math.Min(1024, options.MaxSplats))
        throw new SplatFormatException("Invalid point count or loader limit.");

    var frame = new GaussianFrame(count, 0);
    var separators = new[] { ' ', '\t' };
    var values = new int[7];
    int point = 0;
    for (int i = 1; i < lines.Length; i++)
    {
        if (string.IsNullOrWhiteSpace(lines[i])) continue;
        string[] fields = lines[i].Split(separators, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 7)
            throw new SplatFormatException($"Line {i + 1} needs seven integers.");
        for (int k = 0; k < 7; k++)
        {
            int min = k < 3 ? -32000 : k == 3 ? 1 : 0;
            int max = k < 3 ? 32000 : k == 3 ? 1000 : 255;
            if (!int.TryParse(fields[k], NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out int v) || v < min || v > max)
                throw new SplatFormatException($"Line {i + 1}, field {k + 1} must be {min} to {max}.");
            values[k] = v;
        }

        frame.Rotations[4 * point + 3] = 1f;
        frame.Opacities[point] = 1f;
        for (int c = 0; c < 3; c++)
        {
            int j = 3 * point + c;
            frame.Positions[j] = values[c] * .001f;
            frame.Scales[j] = values[3] * .001f;
            frame.ShDc[j] = (values[c + 4] / 255f - .5f) / GaussianFrame.ShC0;
        }
        point++;
    }
    return new StaticGaussianSource(frame, Name);
}
```

`GaussianFrame(count, 0)` allocates degree-zero color. The player reconstructs the base channel as `0.5 + ShC0 × coefficient`. Writing normalized RGB directly into `ShDc` would change the color. The fourth rotation component is W. Leaving all four components at zero would give an invalid rotation.

In `Editor/DotsImporter.cs` change `[ScriptedImporter(1, "beadpts")]` to `[ScriptedImporter(2, "beadpts")]` so Unity detects the import change. Keep `DotsPlugin.Install()` before the call to `GaussianSplatImporter.Import(context)`. Import workers can run before the Editor callback. Save both files and let Unity finish compiling.

## 4. Draw the data

Save the following as `Assets/heart.beadpts`, again without a byte order mark. Do not add a column header.

```text
BEADPTS 1
-600 -450 0 100 255 80 40
-300 -450 0 100 255 110 40
300 -450 0 100 255 110 40
600 -450 0 100 255 80 40
-900 -150 0 100 255 65 65
0 -150 0 100 255 170 50
900 -150 0 100 255 65 65
-900 150 0 100 255 45 100
900 150 0 100 255 45 100
-600 450 0 100 240 35 140
600 450 0 100 240 35 140
-300 750 0 100 200 30 180
300 750 0 100 200 30 180
0 1050 0 100 145 30 225
```

Select the file, check for **14** Gaussians and add it to the scene. Keep **Flip Y** enabled. Press Play. The two orange lobes should sit above a violet tip. Since this file is a still, the player has no timeline to scrub.

![Unity rendering of the 14-point Beads file](images/beads.png)

## 5. Prove the reader works

| Change one thing at a time | Expected result |
| --- | --- |
| Change the last row's Z from 0 to -500 and radius from 100 to 180 | The tip moves closer and grows. Restore the row before continuing. |
| Set a radius to 0 in a copy of the file | Import fails with the offending line and field. Remove the invalid copy before building. |
| Call `SplatLoaderRegistry.Open("renamed.bin", bytes)` with the original bytes | The signature still finds the reader. The Project window uses the extension to choose its importer. |
| Set `MaxSplats = 10` in `SplatLoadOptions` and open the original through the registry | The loader rejects the 14-point input before allocating the frame. |
| Build the saved scene with managed stripping set to High | The heart must render in the standalone player. Avoid calling `DotsPlugin.Install` from the scene. That would mask a failed startup callback. |

For a shipping plugin, replace the generated README with your actual format specification, choose a new package version and keep your original GUIDs across updates. Add fixtures for truncation, invalid values and unit conversion. Test reopening after a failed load and uninstalling with an active source.

**Next** · [Frame layout, animation and storage](PLUGINS.md#frame-layout) · [Playback from C#](RUNTIME.md) · [Troubleshooting](TROUBLESHOOTING.md)
