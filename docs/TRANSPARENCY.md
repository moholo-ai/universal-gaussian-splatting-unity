# Glass, particles and world-space UI

A transparent pane can cross the middle of a splat cloud. UGS can draw the part behind the pane first and the part in front last, even when a single Gaussian spans both sides. Unity draws the pane with its existing material.

![A blue pane moving through 60,000 Gaussians in a standalone Unity player](devices/transparent-glass.gif)

| Splats drawn first | Per-pixel interleaving | Splats drawn last |
| --- | --- | --- |
| ![Glass covers the whole knot](devices/transparent-early.png) | ![Glass crosses the knot](devices/transparent-split.png) | ![The whole knot covers the glass](devices/transparent-late.png) |

## Try it

Use the development checkout on `main`. The pre.3 release predates this option. In Unity Package Manager, install the [package manifest](../Unity/co.moholo.universalgaussiansplatting/package.json) from disk.

1. Open **Drawing → Transparency Surfaces** on the splat component.
2. Add the transform of a transparent mesh, particle system or world-space UI rectangle. Start with one pane in the default transparent queue, 3000.
3. Move the pane through the cloud. Clear the list to return to normal sorting.

UGS leaves opaque depth testing in place. Screen Space Overlay UI keeps its usual draw order. For a simple backdrop that stays behind a subject, **Render Queue Offset** costs less.

## Limits and cost

- Each queue supplies the nearest surface depth at each pixel. Two overlapping panes that need separate depths require separate queues. Use 3000 for the far one and 3010 for the near one. Unity still orders the transparent objects themselves.
- UGS supports up to four queues, with a free queue between consecutive layers. You must keep them in back-to-front order as the camera moves. Arbitrarily intersecting transparent objects and overlapping particles in one queue can still show ordering errors.
- Each active queue adds one splat draw and a depth region per eye. UGS sorts the cloud once and reuses that order. Skinned meshes and particle systems also incur CPU mesh snapshot costs. The device capacity tables used the default empty list.
- The depth pass uses mesh geometry or a UI rectangle. It cannot reproduce arbitrary vertex displacement, alpha-shaped holes in overlapping layers or refraction. See the [renderer settings](../Unity/co.moholo.universalgaussiansplatting/Documentation~/index.md#transparent-surfaces) for the API and fallback conditions.

## Unity verification

Windows standalone players used Unity 6000.3.8f1, an RTX 4090 and an 800 × 512 camera target. Each test compared the rendered RGB pixels with independent draw-order references. The animation above comes from a separate 60-frame capture.

| Pipeline | API | Glass, UI and particles | Two panes | Restore default output |
| --- | --- | --- | --- | --- |
| Built-in | Direct3D 11 | Exact | Exact | Exact |
| Built-in | Vulkan | Exact | Exact | Exact |
| URP 17.3 | Direct3D 11 | Exact | Exact | Exact |
| URP 17.3 | Vulkan | Exact | Exact | Exact |

The [test scene and pixel checks](../tests/transparency/README.md) also cover orthographic projection, CPU sorting, the GPU view pass and an opaque occluder. These measurements cover desktop rendering. The earlier Quest, mobile and WebXR results do not validate this option.
