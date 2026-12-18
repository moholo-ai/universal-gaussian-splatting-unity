// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Culling in the browser's sort worker: for a clustered scene (<see cref="SplatClusters"/>, spatial packings from
    /// ClusterMinGaussians up) the worker orders only the gaussians of clusters the camera may see, and the draw covers only
    /// those, so gaussians outside the view cost neither sort work nor vertex work (the vertex stage cannot skip them: every
    /// quad corner runs). The test is <see cref="SplatClusterCuller.MayBeSeen"/> (conservative with respect to the vertex
    /// stage's own culling: the same picture while the camera stands still), widened for the motion the camera may make
    /// while the order is on screen: the view by an angle and every cluster box by a distance, each three times the motion
    /// between the last two requests plus a floor. Ordering only what the camera can see before drawing is what
    /// GaussianSplats3D (MIT) does with its splat tree; here it runs on the existing cluster table inside the worker.
    /// </summary>
    public sealed partial class UniversalGaussianRenderer
    {
        /// <summary>Global override of the worker culling (test harness, -webCull). Null = on in browser builds.</summary>
        public static bool? WebCulling;

        /// <summary>Smallest widening of the view for the worker culling, radians (the camera may turn this much before the next order).</summary>
        public static float WebCullMinAngle = 5f * Mathf.Deg2Rad;

        Camera _cullCamera; Matrix4x4 _cullToWorld;
        readonly float[] _cullEye = new float[29];
        readonly Vector4[] _cullPack = new Vector4[6];

        bool WebCullWanted { get { return (WebCulling ?? true) && _clusters != null && _clusters.Count > 0; } }

        /// <summary>The cluster table the worker culls with, or null when it orders every gaussian.</summary>
        SplatClusters WebCullClusters { get { return WebCullWanted ? _clusters : null; } }

        /// <summary>Gaussians the CPU order of this camera holds: all, or fewer when the worker culled.</summary>
        int CpuDrawCount(CameraState st) { return st.DrawCount > 0 && st.DrawCount < _count ? st.DrawCount : _count; }

        /// <summary>For tests: entries of the CPU order a camera is drawn with (the gaussians in it; all of them unless the worker culled).</summary>
        public int CpuOrderEntries(Camera camera)
        {
            CameraState st;
            if (camera == null || !_cameras.TryGetValue(camera, out st) || !st.HasOrder) return 0;
            return CpuDrawCount(st);
        }

        /// <summary>
        /// True when the worker culled the camera's order for another projection, picture size or splat scale than the current
        /// ones (a zoom, a resized window, the load effect's growing): clusters that have come into view since are not in it.
        /// </summary>
        bool WebCullViewChanged(CameraState st)
        {
            Camera cam = _cullCamera;
            if (!WebCullWanted || cam == null || IsStereo(cam) || !st.CullHavePrev) return false;
            return !cam.projectionMatrix.Equals(st.CullProj) || !CullScreenOf(cam).Equals(st.CullScreen);
        }

        Vector3 CullScreenOf(Camera cam)
        {
            float grow = RevealShape.w > 0.5f ? Mathf.Max(1f, RevealShape.y) : 1f;
            return new Vector3(cam.pixelWidth, cam.pixelHeight, splatScale * grow);
        }

        /// <summary>Asks the worker for an order of the current view, culled when the scene has clusters; false = the worker took no request.</summary>
        bool WebSortRequest(CameraState st, Vector4 axis, int bits)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            Camera cam = _cullCamera;
            if (!WebCullWanted || cam == null || IsStereo(cam)) return WebSortWorker.Request(st.WebSort, axis.x, axis.y, axis.z, axis.w, bits);
            Matrix4x4 toWorld = _cullToWorld;
            float grow = RevealShape.w > 0.5f ? Mathf.Max(1f, RevealShape.y) : 1f;
            SplatClusterCuller.Eye e = SplatClusterCuller.MakeEye(cam.worldToCameraMatrix, cam.projectionMatrix, toWorld, cam.nearClipPlane, cam.pixelWidth, cam.pixelHeight, splatScale * grow, 0.3f);
            SplatClusterCuller.Pack(ref e, _cullPack);
            for (int i = 0; i < 6; i++) { _cullEye[i * 4] = _cullPack[i].x; _cullEye[i * 4 + 1] = _cullPack[i].y; _cullEye[i * 4 + 2] = _cullPack[i].z; _cullEye[i * 4 + 3] = _cullPack[i].w; }
            Matrix4x4 toData = toWorld.inverse;
            Vector3 eye = toData.MultiplyPoint3x4(cam.transform.position), fwd = toData.MultiplyVector(cam.transform.forward).normalized;
            Matrix4x4 proj = cam.projectionMatrix;
            // the vertex stage drops a gaussian whose centre lies beyond |ndc| = 1 plus its footprint (the view pass keeps 1.3)
            _cullEye[23] = 1f;
            _cullEye[24] = eye.x; _cullEye[25] = eye.y; _cullEye[26] = eye.z;
            _cullEye[27] = 1f / Mathf.Max(Mathf.Abs(proj.m00), 1e-20f); _cullEye[28] = 1f / Mathf.Max(Mathf.Abs(proj.m11), 1e-20f);
            // the motion between the last two requests, three times over: the order is on screen from about one request
            // interval after it was asked for until the next one lands
            float ang = WebCullMinAngle, move = 0f;
            if (st.CullHavePrev)
            {
                ang += 3f * Mathf.Acos(Mathf.Clamp(Vector3.Dot(fwd, st.CullFwdPrev), -1f, 1f));
                move = 3f * (eye - st.CullEyePrev).magnitude;
            }
            st.CullHavePrev = true; st.CullEyePrev = eye; st.CullFwdPrev = fwd; st.CullProj = proj; st.CullScreen = CullScreenOf(cam);
            return WebSortWorker.RequestCull(st.WebSort, axis.x, axis.y, axis.z, axis.w, bits, _cullEye, Mathf.Min(ang, 1.5f), move);
#else
            return false;
#endif
        }
    }
}
