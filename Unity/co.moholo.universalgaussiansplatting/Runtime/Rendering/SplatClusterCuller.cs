// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Describes a camera for the cluster test that decides on the GPU (CullClusters in MoholoSplatView.compute) which
    /// clusters (<see cref="SplatClusters"/>) it may see, before the view pass runs.
    ///
    /// The rule is conservative with respect to the view pass (Runtime/Resources/MoholoSplatView.compute): a cluster is
    /// skipped only when every gaussian in it would be culled there, including the margin around the picture in which a
    /// gaussian keeps its place in the order (|ndc| up to 1.3 plus its footprint). A gaussian whose centre is off screen but
    /// whose footprint reaches the picture is therefore never skipped. The footprint is bounded from above by the cluster's
    /// largest scale, the nearest depth of its box and the largest stretch of the projection inside that margin.
    /// </summary>
    public static class SplatClusterCuller
    {
        /// <summary>One camera (one eye) as the culling test needs it.</summary>
        public struct Eye
        {
            public Vector4 Row0, Row1, Row3;   // data space -> clip x, y, w
            public Vector4 Depth;              // data space -> view depth (distance in front of the camera)
            public float Near, J2, SigmaScale, LowPass, InvW, InvH;
            public bool Ortho;
        }

        static Vector4 Row(Matrix4x4 m, int r) { return new Vector4(m[r, 0], m[r, 1], m[r, 2], m[r, 3]); }

        /// <summary>
        /// <paramref name="sigmaMul"/> multiplies every scale as the view pass does (size multiplier, load-in growth);
        /// <paramref name="lowPass"/> is the low-pass added to the footprint (pixels squared).
        /// </summary>
        public static Eye MakeEye(Matrix4x4 view, Matrix4x4 proj, Matrix4x4 splatToWorld, float near, float width, float height, float sigmaMul, float lowPass)
        {
            Matrix4x4 toView = view * splatToWorld;
            Matrix4x4 toClip = proj * toView;
            var e = new Eye
            {
                Row0 = Row(toClip, 0), Row1 = Row(toClip, 1), Row3 = Row(toClip, 3),
                Depth = -Row(toView, 2), Near = near, LowPass = lowPass,
                InvW = 1f / Mathf.Max(1f, width), InvH = 1f / Mathf.Max(1f, height),
                Ortho = proj.m33 > 0.5f,
            };
            float p00 = proj.m00, p11 = proj.m11;
            float fx = p00 * 0.5f * width, fy = p11 * 0.5f * height;
            if (e.Ortho) e.J2 = fx * fx + fy * fy;
            else
            {
                float lx = 1.3f / Mathf.Max(Mathf.Abs(p00), 1e-20f), ly = 1.3f / Mathf.Max(Mathf.Abs(p11), 1e-20f);
                e.J2 = fx * fx * (1f + lx * lx) + fy * fy * (1f + ly * ly);
            }
            // largest stretch of the data -> view map: square root of a bound on the largest eigenvalue of A^T A (Gershgorin)
            double bound = 0;
            for (int i = 0; i < 3; i++)
            {
                double row = 0;
                for (int j = 0; j < 3; j++)
                {
                    double s = 0;
                    for (int k = 0; k < 3; k++) s += (double)toView[k, i] * toView[k, j];
                    row += Math.Abs(s);
                }
                bound = Math.Max(bound, row);
            }
            // 1 % margin: scales and rotations reach the GPU as half floats
            e.SigmaScale = (float)Math.Sqrt(bound) * sigmaMul * 1.01f;
            return e;
        }

        static bool BoxOutside(Vector4 r, Vector4 w, float m, float sgn, Vector3 c, Vector3 e)
        {
            Vector4 a = sgn * r - m * w;
            float mid = a.x * c.x + a.y * c.y + a.z * c.z + a.w, h = Mathf.Abs(a.x) * e.x + Mathf.Abs(a.y) * e.y + Mathf.Abs(a.z) * e.z;
            return mid - h > 1e-4f * (Mathf.Abs(mid) + h);
        }

        /// <summary>The GPU rule (CullEye in MoholoSplatView.compute) on the CPU: may cluster q (bounds as in SplatClusters) be seen?</summary>
        public static bool MayBeSeen(ref Eye E, float[] bounds, int q)
        {
            int o = q * SplatClusters.Stride;
            float sigma = bounds[o + 6];
            if (!(sigma < 1e30f)) return true;
            var c = new Vector3(0.5f * (bounds[o] + bounds[o + 3]), 0.5f * (bounds[o + 1] + bounds[o + 4]), 0.5f * (bounds[o + 2] + bounds[o + 5]));
            var e = new Vector3(0.5f * (bounds[o + 3] - bounds[o]), 0.5f * (bounds[o + 4] - bounds[o + 1]), 0.5f * (bounds[o + 5] - bounds[o + 2]));
            if (!(e.x >= 0f && e.y >= 0f && e.z >= 0f) || !(e.x < 1e30f && e.y < 1e30f && e.z < 1e30f)) return true;
            Vector4 d = E.Depth;
            float dc = d.x * c.x + d.y * c.y + d.z * c.z + d.w, de = Mathf.Abs(d.x) * e.x + Mathf.Abs(d.y) * e.y + Mathf.Abs(d.z) * e.z;
            float slack = 1e-4f * (Mathf.Abs(dc) + de) + 1e-6f;
            if (dc + de + slack < E.Near) return false;
            float dmin = Mathf.Max(dc - de - slack, E.Near);
            float s = sigma * E.SigmaScale;
            float l1 = E.Ortho ? s * s * E.J2 + E.LowPass : s * s * E.J2 / (dmin * dmin) + E.LowPass;
            float r1 = Mathf.Min(Mathf.Sqrt(l1), 2048f);
            float mx = (1.3f + 6.8f * r1 * E.InvW) * 1.001f + 1e-4f, my = (1.3f + 6.8f * r1 * E.InvH) * 1.001f + 1e-4f;
            return !(BoxOutside(E.Row0, E.Row3, mx, 1f, c, e) || BoxOutside(E.Row0, E.Row3, mx, -1f, c, e) ||
                     BoxOutside(E.Row1, E.Row3, my, 1f, c, e) || BoxOutside(E.Row1, E.Row3, my, -1f, c, e));
        }

        /// <summary>
        /// The share of a packing's gaussians in super-clusters (SplatClusters.SuperSize clusters each) the eye may see: a cheap,
        /// conservative estimate of how much cluster mode would skip (a few hundred boxes for a million gaussians).
        /// </summary>
        public static float VisibleShare(ref Eye eye, SplatClusters c, int count)
        {
            if (c == null || c.SuperCount == 0 || count <= 0) return 1f;
            long seen = 0;
            for (int s = 0; s < c.SuperCount; s++)
            {
                if (!MayBeSeen(ref eye, c.SuperBounds, s)) continue;
                int q0 = s * SplatClusters.SuperSize, q1 = Math.Min(c.Count, q0 + SplatClusters.SuperSize);
                int end = q1 < c.Count ? c.Start[q1] : count;
                seen += end - c.Start[q0];
            }
            return Math.Min(1f, (float)seen / count);
        }

        /// <summary>The eye as the GPU test (CullClusters in MoholoSplatView.compute) reads it: six vectors.</summary>
        public static void Pack(ref Eye e, Vector4[] to)
        {
            to[0] = e.Row0; to[1] = e.Row1; to[2] = e.Row3; to[3] = e.Depth;
            to[4] = new Vector4(e.Near, e.J2, e.SigmaScale, e.LowPass);
            to[5] = new Vector4(e.InvW, e.InvH, e.Ortho ? 1f : 0f, 0f);
        }
    }
}
