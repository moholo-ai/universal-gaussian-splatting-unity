# File loading and playback

The same Quick Start knot can have very different costs depending on how it reaches the renderer. For example, the Galaxy S20 FE read the 60,000-splat SPZ in 0.64 ms. Opening the bytes and producing the first CPU frame took another 37.59 ms. The larger PLY took 3.51 ms to read and 11.83 ms to open and decode.

## Largest passing count on this grid

| Platform | Target | Static SPLAT / PLY / SPZ | SPLATV | SPLAT sequence | PLY sequence | SPZ sequence |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Quest Pro | 72 | 25,000 each | 10,000 | 25,000 | 25,000 | 10,000 |
| Galaxy S20 FE | 60 | 150,000 each | 10,000 | 10,000 | 10,000 | 10,000 |
| Galaxy S20 FE | 30 | 150,000 each | 25,000 | 60,000 | 60,000 | 25,000 |
| Galaxy S24 | 60 | 150,000 each | 60,000 | 60,000 | 60,000 | 60,000 |
| Galaxy S24 | 30 | 150,000 each | 150,000 | 60,000 | 60,000 | 60,000 |
| Galaxy S26 | 60 | 150,000 each | 60,000 | 60,000 | 60,000 | 60,000 |
| Galaxy S26 | 30 | 150,000 each | 150,000 | 60,000 | 60,000 | 60,000 |
| Windows RTX 4090 | 60 | 150,000 each | 60,000 | 60,000 | 60,000 | 25,000 |
| Windows RTX 4090 | 30 | 150,000 each | 150,000 | 60,000 | 60,000 | 60,000 |

Tested counts were 25k, 60k and 150k for static files, 10k, 25k and 60k for sequences, and all four for SPLATV. A result at the grid ceiling gives a lower bound. Each valid measurement spans four seconds following 0.8 s of warm-up. The [in-memory tests](BENCHMARKS.md) have longer confirmation windows and a different grid.

## File size and median read / first CPU decode at 60,000

Each pair gives milliseconds for two separate operations. The read uses `File.ReadAllBytes`. The second timer covers registry selection, opening from those bytes and `OpenFrame(0)`. Each median uses three trials. OS file caches were left enabled. The numbers reflect application I/O and include neither network transfer nor a guaranteed cold disk read.

| Format | Bytes | Quest Pro | Galaxy S20 FE | Galaxy S24 | Galaxy S26 | Windows RTX 4090 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| SPLAT | 1,920,000 | 0.74 / 8.89 | 1.38 / 14.80 | 0.70 / 7.27 | 0.43 / 5.58 | 1.57 / 10.01 |
| Binary PLY | 4,080,415 | 3.09 / 8.17 | 3.51 / 11.83 | 5.25 / 8.78 | 2.64 / 7.22 | 0.88 / 8.71 |
| SPZ v2 | 799,242 | 0.61 / 22.28 | 0.64 / 37.59 | 0.86 / 20.00 | 0.36 / 14.93 | 0.41 / 17.95 |
| SPLATV | 3,840,044 | 2.72 / 31.50 | 2.79 / 40.98 | 1.44 / 20.31 | 2.45 / 25.22 | 0.99 / 21.16 |

[All I/O trials](devices/files-io.csv) · [Path open and first submission](devices/files-open.csv) · [Playback windows](devices/files-playback.csv)

The path test times the player’s asynchronous `Open(path)` until ready and until the next renderer submission. Both fields measure milliseconds since open and include frame scheduling. A submission does not establish when the display presented the image. For the 60k PLY, the first attempt reached submission in 45.13 ms on Quest Pro, 64.85 ms on Galaxy S20 FE, 54.78 ms on Galaxy S24, 49.35 ms on Galaxy S26 and 49.46 ms on Windows at each device’s higher target.

## Workload and checks

- Unity 6000.3.8f1, Built-in pipeline, free package 1.0.0-pre.2. Quest Pro used Vulkan multiview at 1440 × 1200 per eye and 72 Hz. The Galaxy S20 FE used Vulkan at 2400 × 1080 and the S24 and S26 used Vulkan at 2340 × 1080. The S26 app copied the same 133 packaged test files to local storage before starting the timers. The Direct3D 11 Windows player reported 1024 × 768. These are different pixel workloads.
- Resample the [benchmark knot](BENCHMARKS.md) with the same stride and radius scaling. Static formats store one degree-zero pose. SPLATV stores linear motion in one file and evaluates 60 samples at 30 Hz. Each JSON sequence references 12 numbered still files at 30 Hz. A two-frame cache cannot hold the loop. A new file is read and decoded on every sequential step.
- Rotate the knot through ±22°. With autoplay off, seek once **per Unity frame** to the next sample using `(index + 0.25) / sourceFPS`. This stresses decode and upload at 60 or 72 new poses per second with accelerated playback. Real-time 30 Hz animation can reuse frames. The four dynamic formats use synthetic motion and different sample counts.
- Require at least 98% of target FPS, at most 2% of intervals over 1.5 frame budgets, zero errors, a draw submission every frame and the requested animation index on every step. The playback CSV includes p95 intervals in milliseconds, late intervals, source changes, wrong indices, submissions, decoded frames and average worker time in milliseconds since opening. All 198 uninterrupted windows returned the requested indices with zero Unity errors. Eleven interrupted Quest attempts remain in the CSV and are excluded from the table. Match attempts to playback rows in recording order.

## Captures at 25,000

Readbacks happened outside the timing windows at a fixed object rotation. A and B show the first and last animation samples. A picture here confirms rendering even when the rate missed its target. **Known issue** — the [Quest Pro left eye in SPLATV pose B](devices/files-quest-pro-motion-splatv-25000-b-left.png) contains a stray fragment near the right edge. The paired right eye is clean. The source of this artifact remains unresolved.

| Input | Galaxy S20 FE | Galaxy S24 | Galaxy S26 | Quest Pro left | Quest Pro right | Windows |
| --- | --- | --- | --- | --- | --- | --- |
| SPLAT | [still](devices/files-galaxy-s20-fe-scene-splat-25000.png) | [still](devices/files-galaxy-s24-scene-splat-25000.png) | [still](devices/files-galaxy-s26-scene-splat-25000.png) | [still](devices/files-quest-pro-scene-splat-25000-left.png) | [still](devices/files-quest-pro-scene-splat-25000-right.png) | [still](devices/files-rtx-4090-scene-splat-25000.png) |
| PLY | [still](devices/files-galaxy-s20-fe-scene-ply-25000.png) | [still](devices/files-galaxy-s24-scene-ply-25000.png) | [still](devices/files-galaxy-s26-scene-ply-25000.png) | [still](devices/files-quest-pro-scene-ply-25000-left.png) | [still](devices/files-quest-pro-scene-ply-25000-right.png) | [still](devices/files-rtx-4090-scene-ply-25000.png) |
| SPZ | [still](devices/files-galaxy-s20-fe-scene-spz-25000.png) | [still](devices/files-galaxy-s24-scene-spz-25000.png) | [still](devices/files-galaxy-s26-scene-spz-25000.png) | [still](devices/files-quest-pro-scene-spz-25000-left.png) | [still](devices/files-quest-pro-scene-spz-25000-right.png) | [still](devices/files-rtx-4090-scene-spz-25000.png) |
| SPLATV | [A](devices/files-galaxy-s20-fe-motion-splatv-25000.png) / [B](devices/files-galaxy-s20-fe-motion-splatv-25000-b.png) | [A](devices/files-galaxy-s24-motion-splatv-25000.png) / [B](devices/files-galaxy-s24-motion-splatv-25000-b.png) | [A](devices/files-galaxy-s26-motion-splatv-25000.png) / [B](devices/files-galaxy-s26-motion-splatv-25000-b.png) | [A](devices/files-quest-pro-motion-splatv-25000-left.png) / [B](devices/files-quest-pro-motion-splatv-25000-b-left.png) | [A](devices/files-quest-pro-motion-splatv-25000-right.png) / [B](devices/files-quest-pro-motion-splatv-25000-b-right.png) | [A](devices/files-rtx-4090-motion-splatv-25000.png) / [B](devices/files-rtx-4090-motion-splatv-25000-b.png) |
| SPLAT sequence | [A](devices/files-galaxy-s20-fe-splat-json-25000.png) / [B](devices/files-galaxy-s20-fe-splat-json-25000-b.png) | [A](devices/files-galaxy-s24-splat-json-25000.png) / [B](devices/files-galaxy-s24-splat-json-25000-b.png) | [A](devices/files-galaxy-s26-splat-json-25000.png) / [B](devices/files-galaxy-s26-splat-json-25000-b.png) | [A](devices/files-quest-pro-splat-json-25000-left.png) / [B](devices/files-quest-pro-splat-json-25000-b-left.png) | [A](devices/files-quest-pro-splat-json-25000-right.png) / [B](devices/files-quest-pro-splat-json-25000-b-right.png) | [A](devices/files-rtx-4090-splat-json-25000.png) / [B](devices/files-rtx-4090-splat-json-25000-b.png) |
| PLY sequence | [A](devices/files-galaxy-s20-fe-ply-json-25000.png) / [B](devices/files-galaxy-s20-fe-ply-json-25000-b.png) | [A](devices/files-galaxy-s24-ply-json-25000.png) / [B](devices/files-galaxy-s24-ply-json-25000-b.png) | [A](devices/files-galaxy-s26-ply-json-25000.png) / [B](devices/files-galaxy-s26-ply-json-25000-b.png) | [A](devices/files-quest-pro-ply-json-25000-left.png) / [B](devices/files-quest-pro-ply-json-25000-b-left.png) | [A](devices/files-quest-pro-ply-json-25000-right.png) / [B](devices/files-quest-pro-ply-json-25000-b-right.png) | [A](devices/files-rtx-4090-ply-json-25000.png) / [B](devices/files-rtx-4090-ply-json-25000-b.png) |
| SPZ sequence | [A](devices/files-galaxy-s20-fe-spz-json-25000.png) / [B](devices/files-galaxy-s20-fe-spz-json-25000-b.png) | [A](devices/files-galaxy-s24-spz-json-25000.png) / [B](devices/files-galaxy-s24-spz-json-25000-b.png) | [A](devices/files-galaxy-s26-spz-json-25000.png) / [B](devices/files-galaxy-s26-spz-json-25000-b.png) | [A](devices/files-quest-pro-spz-json-25000-left.png) / [B](devices/files-quest-pro-spz-json-25000-b-left.png) | [A](devices/files-quest-pro-spz-json-25000-right.png) / [B](devices/files-quest-pro-spz-json-25000-b-right.png) | [A](devices/files-rtx-4090-spz-json-25000.png) / [B](devices/files-rtx-4090-spz-json-25000-b.png) |
