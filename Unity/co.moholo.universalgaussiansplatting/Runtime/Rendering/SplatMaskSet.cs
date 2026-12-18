// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>Shape of a mask: a unit shape placed by the mask's transform (see MoholoSplatMask.cginc).</summary>
    public enum SplatMaskShape
    {
        Box = 0,
        Ellipsoid = 1,
        Cylinder = 2,
        /// <summary>The convex body around a set of points (keys).</summary>
        Convex = 3,
    }

    /// <summary>What a mask does with the gaussians inside it.</summary>
    public enum SplatMaskMode
    {
        /// <summary>Only what is inside the shape is drawn.</summary>
        KeepInside = 0,
        /// <summary>What is inside the shape is not drawn.</summary>
        RemoveInside = 1,
    }

    /// <summary>
    /// The masks acting on one renderer, in the form the shaders take (the uniforms of MoholoSplatMask.cginc), with the
    /// same function on the CPU. All positions are in the data's own space (the renderer's splat space).
    /// </summary>
    public sealed class SplatMaskSet
    {
        public const int MaxMasks = 4, MaxPlanes = 24;

        /// <summary>Masks in use.</summary>
        public int Count { get; private set; }
        /// <summary>Changes whenever the content does (the order of a sorted frame depends on what the masks remove).</summary>
        public int Version { get; private set; }
        /// <summary>True when every mask in the set stood still since the previous <see cref="End"/>.</summary>
        public bool Still { get; private set; }

        readonly Matrix4x4[] _m = new Matrix4x4[MaxMasks];
        readonly Vector4[] _a = new Vector4[MaxMasks], _b = new Vector4[MaxMasks], _planes = new Vector4[MaxPlanes];
        readonly Matrix4x4[] _m0 = new Matrix4x4[MaxMasks];
        readonly Vector4[] _a0 = new Vector4[MaxMasks], _b0 = new Vector4[MaxMasks], _planes0 = new Vector4[MaxPlanes];
        int _count0 = -1, _planeCount;

        static readonly int IdInfo = Shader.PropertyToID("_SplatMaskInfo"), IdM = Shader.PropertyToID("_SplatMaskM"), IdA = Shader.PropertyToID("_SplatMaskA"),
                            IdB = Shader.PropertyToID("_SplatMaskB"), IdPlanes = Shader.PropertyToID("_SplatMaskPlanes");

        /// <summary>Starts a new description (the masks are then added with <see cref="Add"/>, and <see cref="End"/> closes it).</summary>
        public void Begin() { Count = 0; _planeCount = 0; }

        /// <summary>
        /// Adds a mask. <paramref name="dataToMask"/> takes a position in the data's space to the mask's own space (where the shape is
        /// the unit shape); <paramref name="feather"/> is the depth of the soft edge as a share of the way to the centre (0 = hard edge,
        /// 1 = fading all the way in); <paramref name="planes"/> are the planes of a convex shape (xyz = unit normal pointing inside,
        /// w = offset, in the mask's space). Returns false when the set is full.
        /// </summary>
        public bool Add(SplatMaskShape shape, SplatMaskMode mode, Matrix4x4 dataToMask, float feather, Vector4[] planes = null, int planeCount = 0)
        {
            if (Count >= MaxMasks) return false;
            int first = _planeCount;
            if (shape == SplatMaskShape.Convex)
            {
                if (planes == null || planeCount < 4) return true; // not a body yet: no effect
                planeCount = Math.Min(planeCount, MaxPlanes - _planeCount);
                if (planeCount < 4) return false;
                Array.Copy(planes, 0, _planes, _planeCount, planeCount); _planeCount += planeCount;
            }
            else planeCount = 0;
            float depth = Mathf.Clamp01(feather) * 0.5f;
            _m[Count] = dataToMask;
            _a[Count] = new Vector4((int)shape, depth > 1e-6f ? 1f / depth : 0f, mode == SplatMaskMode.RemoveInside ? 1f : 0f, first);
            _b[Count] = new Vector4(planeCount, 0, 0, 0);
            Count++;
            return true;
        }

        /// <summary>Closes the description: the version moves when anything changed.</summary>
        public void End()
        {
            bool same = Count == _count0;
            for (int i = 0; same && i < Count; i++) same = _m[i].Equals(_m0[i]) && _a[i].Equals(_a0[i]) && _b[i].Equals(_b0[i]);
            for (int i = 0; same && i < _planeCount; i++) same = _planes[i].Equals(_planes0[i]);
            Still = same;
            if (same) return;
            Version++; _count0 = Count;
            Array.Copy(_m, _m0, MaxMasks); Array.Copy(_a, _a0, MaxMasks); Array.Copy(_b, _b0, MaxMasks); Array.Copy(_planes, _planes0, MaxPlanes);
        }

        /// <summary>The uniforms on a material property block (arrays are always set whole: their size is fixed by the first set).</summary>
        public void Apply(MaterialPropertyBlock props)
        {
            props.SetVector(IdInfo, new Vector4(Count, 0, 0, 0));
            props.SetMatrixArray(IdM, _m); props.SetVectorArray(IdA, _a); props.SetVectorArray(IdB, _b); props.SetVectorArray(IdPlanes, _planes);
        }

        /// <summary>The uniforms on a compute shader.</summary>
        public void Apply(ComputeShader cs)
        {
            cs.SetVector(IdInfo, new Vector4(Count, 0, 0, 0));
            cs.SetMatrixArray(IdM, _m); cs.SetVectorArray(IdA, _a); cs.SetVectorArray(IdB, _b); cs.SetVectorArray(IdPlanes, _planes);
        }

        /// <summary>Switches masks off on a compute shader (for a pass that has no set).</summary>
        public static void Clear(ComputeShader cs) { cs.SetVector(IdInfo, Vector4.zero); }
        public static void Clear(MaterialPropertyBlock props) { props.SetVector(IdInfo, Vector4.zero); }

        /// <summary>How much of a gaussian centred at <paramref name="p"/> (data space) is left: 0 = removed, 1 = untouched. The same function as MaskAt in the shaders.</summary>
        public float Weight(Vector3 p)
        {
            float w = 1f;
            for (int m = 0; m < Count; m++)
            {
                Vector3 q = _m[m].MultiplyPoint3x4(p); Vector4 a = _a[m];
                float depth;
                if (a.x < 0.5f) depth = 0.5f - Mathf.Max(Mathf.Abs(q.x), Mathf.Max(Mathf.Abs(q.y), Mathf.Abs(q.z)));
                else if (a.x < 1.5f) depth = 0.5f - q.magnitude;
                else if (a.x < 2.5f) depth = Mathf.Min(0.5f - Mathf.Sqrt(q.x * q.x + q.z * q.z), 0.5f - Mathf.Abs(q.y));
                else
                {
                    depth = float.MaxValue; int first = (int)(a.w + 0.5f), n = (int)(_b[m].x + 0.5f);
                    for (int k = 0; k < n; k++) { Vector4 pl = _planes[first + k]; depth = Mathf.Min(depth, pl.x * q.x + pl.y * q.y + pl.z * q.z + pl.w); }
                }
                float inside = a.y > 0f ? Mathf.Clamp01(depth * a.y) : (depth >= 0f ? 1f : 0f);
                inside = inside * inside * (3f - 2f * inside);
                w *= a.z > 0.5f ? 1f - inside : inside;
                if (w <= 0f) return 0f;
            }
            return w;
        }

        /// <summary>A copy that no longer changes (for work on another thread).</summary>
        public SplatMaskSet Snapshot()
        {
            var c = new SplatMaskSet { Count = Count, Version = Version, _planeCount = _planeCount };
            Array.Copy(_m, c._m, MaxMasks); Array.Copy(_a, c._a, MaxMasks); Array.Copy(_b, c._b, MaxMasks); Array.Copy(_planes, c._planes, MaxPlanes);
            return c;
        }

        /// <summary>
        /// The frame without the gaussians these masks remove: a new frame (the input is not touched), or the input itself when
        /// nothing is removed. With <paramref name="fade"/> the opacity of a gaussian inside a soft edge is scaled as the shaders
        /// would, so the result needs no mask any more; without it only the removed gaussians are left out and the masks still
        /// have to be applied when drawing (which changes nothing for the ones already gone).
        /// </summary>
        public GaussianFrame Filter(GaussianFrame f, bool fade)
        {
            if (Count == 0 || f == null || f.Count == 0) return f;
            int n = f.Count; var w = new float[n]; int kept = 0; bool faded = false;
            for (int i = 0; i < n; i++)
            {
                float v = Weight(new Vector3(f.Positions[i * 3], f.Positions[i * 3 + 1], f.Positions[i * 3 + 2]));
                w[i] = v; if (v > 0f) { kept++; if (v < 1f) faded = true; }
            }
            if (kept == n && !(fade && faded)) return f;
            int rest = f.ShRest != null ? GaussianFrame.RestCoeffCount(f.ShDegree) * 3 : 0;
            var o = new GaussianFrame(kept, rest > 0 ? f.ShDegree : 0) { ShDegree = f.ShDegree };
            if (rest == 0) o.ShRest = null;
            if (f.ShDegrees != null) o.ShDegrees = new byte[kept];
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                if (!(w[i] > 0f)) continue;
                Array.Copy(f.Positions, i * 3, o.Positions, k * 3, 3); Array.Copy(f.Scales, i * 3, o.Scales, k * 3, 3); Array.Copy(f.Rotations, i * 4, o.Rotations, k * 4, 4);
                Array.Copy(f.ShDc, i * 3, o.ShDc, k * 3, 3);
                if (rest > 0) Array.Copy(f.ShRest, (long)i * rest, o.ShRest, (long)k * rest, rest);
                o.Opacities[k] = fade ? f.Opacities[i] * w[i] : f.Opacities[i];
                if (o.ShDegrees != null) o.ShDegrees[k] = f.ShDegrees[i];
                k++;
            }
            return o;
        }

        /// <summary>
        /// The planes of the convex body around <paramref name="points"/> (xyz = unit normal pointing inside, w = offset), at most
        /// <see cref="MaxPlanes"/>; returns their number (0 when the points do not span a body). Points inside the body of the
        /// others change nothing.
        /// </summary>
        public static int ConvexPlanes(System.Collections.Generic.IList<Vector3> points, Vector4[] planes)
        {
            int n = points != null ? points.Count : 0, count = 0;
            if (n < 4) return 0;
            float size = 0f; for (int i = 1; i < n; i++) size = Mathf.Max(size, (points[i] - points[0]).magnitude);
            if (size <= 0f) return 0;
            float eps = size * 1e-4f;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    for (int k = j + 1; k < n; k++)
                    {
                        Vector3 nrm = Vector3.Cross(points[j] - points[i], points[k] - points[i]);
                        float len = nrm.magnitude; if (len < size * size * 1e-6f) continue;
                        nrm /= len; float d = -Vector3.Dot(nrm, points[i]);
                        bool pos = false, neg = false;
                        for (int q = 0; q < n && !(pos && neg); q++) { float s = Vector3.Dot(nrm, points[q]) + d; if (s > eps) pos = true; else if (s < -eps) neg = true; }
                        if (pos && neg) continue;   // not a face: points on both sides
                        if (!pos && !neg) continue; // all points in one plane: no body
                        var pl = pos ? new Vector4(nrm.x, nrm.y, nrm.z, d) : new Vector4(-nrm.x, -nrm.y, -nrm.z, -d);
                        bool dup = false;
                        for (int q = 0; q < count && !dup; q++)
                            dup = pl.x * planes[q].x + pl.y * planes[q].y + pl.z * planes[q].z > 0.99999f && Mathf.Abs(pl.w - planes[q].w) < eps;
                        if (dup) continue;
                        if (count >= planes.Length || count >= MaxPlanes) return count;
                        planes[count++] = pl;
                    }
            return count;
        }
    }
}
