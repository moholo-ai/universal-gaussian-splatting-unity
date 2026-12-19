// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Moholo.UniversalGaussianSplatting
{
    public sealed partial class UniversalGaussianRenderer
    {
        [Tooltip("Optional transparent meshes, particle systems or world-space UI rectangles. Drag their transforms here. Use queues 2502–3999 at least two apart, farthest first. One depth per pixel per queue, up to four queues. Overrides Target and Render Queue Offset while active.")]
        public Transform[] transparencySurfaces = Array.Empty<Transform>();

        // Per camera because Unity may consume a submitted draw after another camera has been prepared.
        sealed class SurfacePass : IDisposable
        {
            const int Limit = 4;
            static readonly int VP = Shader.PropertyToID("_MoholoSurfaceVP");
            static readonly int Z = Shader.PropertyToID("_MoholoSurfaceZ");
            static readonly int Depth = Shader.PropertyToID("_SplatSurfaceDepth");
            static readonly int Tiles = Shader.PropertyToID("_SplatTiles");
            static readonly int Band = Shader.PropertyToID("_SplatBand");
            readonly int[] queues = new int[Limit];
            readonly Material[] bands = new Material[Limit + 1];
            readonly List<Material> shared = new List<Material>();
            readonly CommandBuffer commands = new CommandBuffer { name = "Splat transparent surface depths" };
            struct Surface
            {
                public Mesh mesh;
                public Matrix4x4 matrix;
                public int submesh, queue;
            }
            readonly List<Surface> surfaces = new List<Surface>();
            readonly List<Mesh> baked = new List<Mesh>();
            int used, layers;
            Material depthMaterial;
            Mesh panel;
            RenderTexture atlas;
            bool warned;

            public void Dispose()
            {
                commands.Release();
                Release(atlas); Release(panel); Release(depthMaterial);
                foreach (Material m in bands) Release(m);
                foreach (Mesh mesh in baked) Release(mesh);
            }

            Mesh Snapshot()
            {
                if (used == baked.Count)
                {
                    var mesh = new Mesh { name = "Splat surface snapshot", hideFlags = HideFlags.HideAndDontSave };
                    mesh.MarkDynamic();
                    baked.Add(mesh);
                }
                return baked[used++];
            }

            void Collect(Transform t, Camera camera)
            {
                if (t == null || !t.gameObject.activeInHierarchy || (camera.cullingMask & (1 << t.gameObject.layer)) == 0) return;
                Matrix4x4 matrix = t.localToWorldMatrix;
                Mesh mesh = null;
                if (t.TryGetComponent(out Renderer r))
                {
                    if (!r.enabled || r.forceRenderingOff || r.shadowCastingMode == ShadowCastingMode.ShadowsOnly) return;
                    r.GetSharedMaterials(shared);
                    if (r is MeshRenderer && t.TryGetComponent(out MeshFilter filter)) mesh = filter.sharedMesh;
                    else if (r is SkinnedMeshRenderer skin && skin.sharedMesh != null)
                    {
                        mesh = Snapshot();
                        skin.BakeMesh(mesh);
                    }
#if MOHOLO_PARTICLE_MODULE
                    else if (r is ParticleSystemRenderer particles)
                    {
                        mesh = Snapshot();
                        particles.BakeMesh(mesh, camera, ParticleSystemBakeMeshOptions.BakeRotationAndScale | ParticleSystemBakeMeshOptions.BakePosition);
                        matrix = Matrix4x4.identity;
                    }
#endif
                    if (mesh == null) return;
                    for (int i = 0; i < Math.Min(mesh.subMeshCount, shared.Count); i++)
                        if (shared[i] != null && shared[i].renderQueue > 2500)
                            surfaces.Add(new Surface { mesh = mesh, matrix = matrix, submesh = i, queue = shared[i].renderQueue });
                }
#if MOHOLO_UI_MODULE
                else if (t is RectTransform rect)
                {
                    Canvas canvas = rect.GetComponentInParent<Canvas>();
                    if (canvas == null || !canvas.isActiveAndEnabled || canvas.rootCanvas.renderMode != RenderMode.WorldSpace) return;
                    var cr = rect.GetComponent<CanvasRenderer>();
                    Material ui = cr != null && cr.materialCount > 0 ? cr.GetMaterial(0) : null;
                    if (panel == null)
                    {
                        panel = new Mesh { name = "Splat UI surface", hideFlags = HideFlags.HideAndDontSave };
                        panel.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, new Vector3(1, 1, 0) };
                        panel.triangles = new[] { 0, 2, 1, 2, 3, 1 };
                    }
                    Rect b = rect.rect;
                    matrix *= Matrix4x4.TRS(b.min, Quaternion.identity, new Vector3(b.width, b.height, 1));
                    surfaces.Add(new Surface { mesh = panel, matrix = matrix, queue = ui != null ? ui.renderQueue : 3000 });
                }
#endif
            }

            int Fallback(string message)
            {
                if (!warned) Debug.LogWarning("UGS transparency: " + message + " Using normal layer sorting.");
                warned = true;
                return 0;
            }

            public int Prepare(Camera camera, Transform[] targets, MaterialPropertyBlock props)
            {
                layers = used = 0;
                surfaces.Clear();
                foreach (Transform target in targets) Collect(target, camera);
                foreach (Surface s in surfaces)
                {
                    int j = Array.BinarySearch(queues, 0, layers, s.queue);
                    if (j >= 0) continue;
                    if (layers == Limit) return Fallback("At most four distinct queues are supported.");
                    j = ~j;
                    Array.Copy(queues, j, queues, j + 1, layers - j);
                    queues[j] = s.queue;
                    layers++;
                }
                if (layers == 0) return 0;
                if (queues[0] < 2502 || queues[layers - 1] > 3999) return Fallback("Use queues 2502 through 3999.");
                for (int i = 1; i < layers; ++i)
                    if (queues[i] - queues[i - 1] < 2) return Fallback("Leave a free queue between successive layers.");
                if (depthMaterial == null)
                {
                    Shader shader = Resources.Load<Shader>("MoholoSplatSurface");
                    if (shader == null || !shader.isSupported) return Fallback("Surface shader unavailable.");
                    depthMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                }
                int eyes = IsStereo(camera) ? 2 : 1;
                int width = eyes == 2 ? SplatXr.EyeWidth(camera) : camera.scaledPixelWidth;
                int height = eyes == 2 ? SplatXr.EyeHeight(camera) : camera.scaledPixelHeight;
                width = Mathf.Clamp(width, 1, SystemInfo.maxTextureSize / (layers * eyes));
                height = Mathf.Clamp(height, 1, SystemInfo.maxTextureSize);
                int total = width * layers * eyes;
                if (atlas == null || atlas.width != total || atlas.height != height)
                {
                    Release(atlas); atlas = null;
                    if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat))
                        return Fallback("Single-channel float targets unavailable.");
                    atlas = new RenderTexture(total, height, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
                    {
                        name = "Splat surface depths", filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave
                    };
                }
                if (!atlas.IsCreated() && !atlas.Create()) return Fallback("Could not allocate the depth atlas.");
                commands.Clear();
                commands.SetRenderTarget(atlas);
                commands.ClearRenderTarget(true, true, Color.clear);
                for (int e = 0; e < eyes; ++e)
                {
                    var eye = (Camera.StereoscopicEye)e;
                    Matrix4x4 view = eyes == 1 ? camera.worldToCameraMatrix : camera.GetStereoViewMatrix(eye);
                    Matrix4x4 proj = eyes == 1 ? camera.projectionMatrix : camera.GetStereoProjectionMatrix(eye);
                    commands.SetGlobalMatrix(VP, GL.GetGPUProjectionMatrix(proj, true) * view);
                    commands.SetGlobalVector(Z, -view.GetRow(2));
                    for (int k = 0; k < layers; k++)
                    {
                        commands.SetViewport(new Rect((k * eyes + e) * width, 0, width, height));
                        foreach (Surface s in surfaces)
                            if (s.queue == queues[k]) commands.DrawMesh(s.mesh, s.matrix, depthMaterial, s.submesh, 0);
                    }
                }
                Graphics.ExecuteCommandBuffer(commands);
                props.SetTexture(Depth, atlas);
                props.SetVector(Tiles, new Vector4(width, height, layers, eyes));
                warned = false;
                return layers;
            }

            public Material ForBand(Material original, int index)
            {
                Material m = bands[index];
                if (m == null || m.shader != original.shader)
                {
                    Release(m);
                    bands[index] = m = new Material(original) { hideFlags = HideFlags.HideAndDontSave };
                }
                else m.CopyPropertiesFromMaterial(original);
                m.EnableKeyword("MOHOLO_TRANSPARENCY");
                m.renderQueue = index == 0 ? queues[0] - 1 : queues[index - 1] + 1;
                m.SetInt(Band, index);
                return m;
            }
        }

        void DrawLayers(RenderParams rp, GraphicsBuffer indices, GraphicsBuffer args, int vertices, int repeats)
        {
            var state = _cameras[rp.camera];
            int layers = 0;
            if (transparencySurfaces != null && transparencySurfaces.Length > 0)
            {
                if (state.Surfaces == null) state.Surfaces = new SurfacePass();
                layers = state.Surfaces.Prepare(rp.camera, transparencySurfaces, rp.matProps);
            }
            else if (state.Surfaces != null) { state.Surfaces.Dispose(); state.Surfaces = null; }
            OffscreenActive = layers == 0 && UseOffscreen(rp.camera);
            if (OffscreenActive)
            {
                SubmitOffscreen(rp.camera, rp.material, rp.matProps, args, vertices, indices);
                return;
            }
            RemoveLayerCommand(rp.camera);
            Material original = rp.material;
            for (int band = 0; band <= layers; ++band)
            {
                if (layers > 0) rp.material = state.Surfaces.ForBand(original, band);
                for (int rep = 0; rep <= repeats; ++rep)
                {
                    if (indices != null)
                    {
                        if (args != null) Graphics.RenderPrimitivesIndexedIndirect(rp, MeshTopology.Triangles, indices, args, 1);
                        else Graphics.RenderPrimitivesIndexed(rp, MeshTopology.Triangles, indices, vertices);
                    }
                    else if (args != null) Graphics.RenderPrimitivesIndirect(rp, MeshTopology.Triangles, args, 1);
                    else Graphics.RenderPrimitives(rp, MeshTopology.Triangles, vertices, 1);
                }
            }
        }
    }
}
