[Documentation](README.md) / Data

# Choose a format and open your data

Start with how the data will reach the device. A single file can travel with the scene, live outside the build, or download at runtime. A manifest needs a way to read its neighboring files.

## Choose an input

| What you have | Recommended route | What to check |
| --- | --- | --- |
| One capture that ships with a scene | Import under `Assets` and assign **Asset** | Unity embeds the original file bytes in the asset. Check your build size. |
| A large file you want to replace between runs | Use a readable local path in **File or URL** | The device needs the file at runtime. A developer's absolute path is machine-specific. |
| A self-contained file shipped as raw data | Put it in `Assets/StreamingAssets` and enter a relative path, e.g. `gallery/hall.spz` | Use the path below StreamingAssets. Avoid a leading slash. |
| A downloadable capture | Use an HTTPS URL to the actual file | Ordinary downloads finish before decoding. Check the downloaded bytes and filename. |
| A folder, numbered sequence or data with sidecars | Keep the tree intact on a readable filesystem or provide a storage adapter | All relative filenames must resolve, including exact case. |
| A prepared SOG level-of-detail tree | Open the `lod-meta.json` index on a threaded platform | Preserve each chunk's metadata and images. [Streaming details](#stream-a-large-sog-scene) |

Clear **Asset** before relying on the **File or URL** field. The component prefers the assigned asset when enabled or reloaded. Its file picker stores paths inside StreamingAssets relative to that folder. A relative string that already exists as a file or directory in the working directory resolves there first.

The Project importer uses the filename extension to create a `GaussianSplatAsset`. The loader registry selects a reader by probing bytes and names. A format can work through a runtime path even when its Project importer is missing. Each imported asset contains one file. Importing a directory of textures beside a manifest does not automatically bundle them into that asset.

## Format reference

| Input | Data the reader expects | Practical check |
| --- | --- | --- |
| `.ply` | ASCII or binary Gaussian PLY, including degree 0–3 spherical harmonics (SH). Plain point clouds appear as small dots. | Check the header and vertex properties if a trained scene looks like a point cloud. |
| `.compressed.ply` | Compressed PLY with the supported chunk and packed vertex layout | A compressed archive of a normal PLY needs extraction first. |
| `.splat` | Headerless 32-byte records with degree-zero color | Keep the suffix. Divide byte length by 32 for a point count sanity check. |
| `.ksplat` | KSPLAT with compression levels 0–2 | Verify the exporter version and compression level. |
| `.spz` | Versions 1–4 | Start with a single file. Check SH detail after import. |
| `.sog` or `meta.json` | SOG versions 1–3 with lossless WebP images | Use a bundled file for single-file delivery. Load unbundled metadata with its companion images. |
| `.glb` or `.gltf` | `KHR_gaussian_splatting` content | An ordinary mesh asset has no Gaussian data. Use a filesystem path for external buffers. |
| `.usda`, `.usdc`, `.usd`, `.usdz` | `ParticleField3DGaussianSplat` data | Check for the Gaussian primitive before diagnosing a missing mesh or material. |
| `.splatv` | Experimental animated data with a normalized time span | The reader interprets one pass as two seconds at 30 poses per second. Check motion and opacity against the source. |
| `.json` or a numbered directory | Sequence of still captures | Use a manifest for explicit order and cadence. |
| `lod-meta.json` | A spatial index into SOG chunks at different resolutions | Start at the top-level index. A single chunk contains only part of the scene. |

For glTF and USD, select **Gaussian Splat Importer** in the file's importer selector for a self-contained asset. The package leaves these extensions available to other importers. See [importer conflicts](TROUBLESHOOTING.md#installation-and-import) if a different package owns PLY or SPLAT.

**Spherical harmonics** store color that varies with viewing direction. Degree zero stores a single base color. Increasing **Max SH Degree** cannot reconstruct coefficients absent from the file. If you reduce the degree before loading, reload the source after raising it.

## Play a sequence

A sequence stores a complete still for each pose. It is useful for files exported independently or for changing geometry. Keep each frame in the same coordinate system, scale and format. A sequence of a moving person can play alongside a single static environment. This keeps the environment out of each pose file.

### A three-frame exercise

Use three distinct still SPLAT files, or copy the first three poses from the [Canyon project](CANYON.md) and give the copies the following names. Start on a desktop with an ordinary readable folder.

```text
Wave/
  clip.json
  frame_0001.splat
  frame_0002.splat
  frame_0003.splat
```

Save `clip.json` alongside the frames. Use a plain UTF-8 file. At 2 FPS each pose stays visible for half a second.

```json
{
  "splatSequence": 1,
  "fps": 2,
  "pattern": "frame_{0:0000}.splat",
  "start": 1,
  "count": 3
}
```

1. Add **GameObject → Moholo → Universal Gaussian Splatting**. Clear **Asset**. Set **File or URL** to the full filesystem path to `clip.json` and reload.
2. Check that the source reports three frames. Enable **Loop** and **Auto Play**. Press Play. The loop lasts 1.5 seconds.
3. Exit Play Mode. With **Preview In Editor** off, move **Time (s)** to 0.25, 0.75 and 1.25 seconds in turn. Frame numbers are zero-based even though the example filenames start at 1. If you used three copies of one still, the counter changes while the image stays the same.
4. To reverse the order, replace the manifest contents with the explicit list below and reload.

```json
{
  "splatSequence": 1,
  "fps": 2,
  "files": ["frame_0003.splat", "frame_0002.splat", "frame_0001.splat"]
}
```

### Rules for manifests and folders

- Keep `splatSequence` near the beginning. Detection examines at most the first 4,096 bytes. Use either `files` or `pattern`. The list must contain at least one filename. Entries resolve relative to the manifest.
- `fps` defaults to 30. Use a positive number up to 1,000. `start` defaults to 0. With `pattern`, `count` must be between 1 and 1,000,000. `{0:0000}` formats the index with at least four digits. `{0}` leaves it unpadded.
- Opening a directory directly looks for at least two files with the same recognized extension and a trailing run of 1–12 digits. It orders them numerically. Keep one take per directory. Supported folder suffixes are `.ply`, `.compressed.ply`, `.spz`, `.splat`, `.sog` and `.ksplat`. The default folder rate is 30 FPS. The lower-level API accepts `SplatLoadOptions.SequenceFrameRate`.
- The sequence opens the first frame immediately and reads later frames on demand. A missing last frame may appear only near the end. Scrub the entire timeline before shipping. Do not nest sequence manifests.

[Sequence reader](../Unity/co.moholo.universalgaussiansplatting/Runtime/Formats/SequenceLoader.cs) · [Player controls](RUNTIME.md) · [Measured file costs](FILES.md)

## Filesystems, downloads and memory

On a desktop, a path can resolve adjacent files. The ordinary HTTP download path and `Open(name, bytes)` supply one main file. A JSON document can parse successfully and still fail when the reader asks for its first neighbor. This also matters where StreamingAssets resolves to a URL or a path inside a packaged application.

For multi-file content, choose a delivery plan before building.

- Copy all files to an accessible directory while keeping their relative structure. Open its local manifest after copying finishes.
- For embedded files, use a storage implementation with `ReadMain`, `Exists` and `Read`, then pass the opened source to the player. The [Canyon example](CANYON.md#how-playback-works) uses imported frame bytes.
- For a network-specific format, implement a narrowly matched [URL plugin](PLUGINS.md#storage-and-network-access). Verify that the target can execute the work.

For ordinary HTTPS, use a URL that returns data directly. An HTML preview page, authentication redirect or JSON error body can all look like an unknown format. In browser builds, check the request in browser developer tools and verify the data server permits requests from the application's origin.

## Stream a large SOG scene

Use this path when the capture already has a spatial hierarchy. Loading an ordinary `.sog` does not create a hierarchy.

1. Keep `lod-meta.json`, all listed chunk metadata and their images in the exported directory structure. Test the local index first.
2. Set **File or URL** to the index path or its HTTPS URL. Select **Loading & Streaming → View Camera** when the scene has more than one camera. The main camera is the fallback.
3. Move close to one part of the scene and wait for progress. Move away and check again. Monitor `StreamProgress` for the current view. Check the server's request log if only some regions load.
4. For authored distances, supply ascending values in the index or set the player's `lodDistances` before opening. For example, thresholds 4 and 12 select level 0 below 4 scene units, level 1 between 4 and 12 and the coarser level beyond 12, provided those levels exist.

Distance is measured to each leaf's bounding box. The player's nonempty distance array overrides the file. With neither supplied, the reader derives thresholds from the scene bounds. The legacy `maxGaussians` field has no effect on this selection. Budget for the densest view along the camera path.

Streamed SOG requires background threads. Use a bundled, appropriately sized SOG for WebGL. For an index packaged inside Android StreamingAssets, the player extracts the tree to disk before opening it in Play Mode. Allow space and startup time for that copy.

[Streamed SOG reader](../Unity/co.moholo.universalgaussiansplatting/Runtime/Formats/StreamedSogLoader.cs) · [Rendering and memory](RENDERING.md) · [All readers](../Unity/co.moholo.universalgaussiansplatting/Runtime/Formats)
