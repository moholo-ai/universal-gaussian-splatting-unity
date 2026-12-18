// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System.Collections.Generic;
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Masks out part of a gaussian scene or clip: a shape in space that keeps only the gaussians inside it, or removes them.
    ///
    /// The shape is a unit box, ellipsoid or cylinder placed by this object's transform (move, rotate and scale it like any
    /// object, in the Scene view or from an animation), or the convex body around a set of keys (points in this object's
    /// space, dragged in the Scene view). Feather gives the shape a soft edge. Everything here can be animated (Animation
    /// window, Timeline, code): the mask is evaluated for every gaussian of every drawn frame, before any other work on it.
    ///
    /// Which renderers it acts on: the ones listed in Targets; with an empty list, the renderer this object is a child of
    /// (or sits on); a mask outside any renderer acts on all of them. A renderer takes at most
    /// <see cref="SplatMaskSet.MaxMasks"/> masks; their effects combine (keep A and keep B = what is inside both).
    /// </summary>
    [ExecuteAlways]
    [AddComponentMenu("Moholo/Splat Mask")]
    public sealed class SplatMask : MonoBehaviour
    {
        [Tooltip("Box, ellipsoid and cylinder are unit shapes placed by this object's transform. Convex is the body around the keys.")]
        public SplatMaskShape shape = SplatMaskShape.Box;
        [Tooltip("Keep Inside draws only what is inside the shape; Remove Inside cuts the shape out.")]
        public SplatMaskMode mode = SplatMaskMode.KeepInside;
        [Range(0f, 1f)]
        [Tooltip("Soft edge: how far inside the surface the gaussians fade in, as a share of the way to the centre (0 = hard edge).")]
        public float feather;
        [Tooltip("Convex: the points the body is drawn around, in this object's space. Add keys on the edges in the Scene view and drag them.")]
        public List<Vector3> keys = new List<Vector3>();
        [Tooltip("Renderers this mask acts on. Empty: the renderer this object belongs to, or every renderer when it belongs to none.")]
        public List<UniversalGaussianRenderer> targets = new List<UniversalGaussianRenderer>();

        static readonly List<SplatMask> s_all = new List<SplatMask>();
        readonly Vector4[] _planes = new Vector4[SplatMaskSet.MaxPlanes];
        int _planeCount, _keysHash = -1;
        UniversalGaussianRenderer _owner; bool _ownerKnown;

        /// <summary>Most keys a convex mask takes (a body around more points could have more faces than a renderer takes planes).</summary>
        public const int MaxKeys = SplatMaskSet.MaxPlanes / 2 + 2;

        /// <summary>The corners of the unit box: the keys a convex mask starts from.</summary>
        public static readonly Vector3[] BoxCorners =
        {
            new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f), new Vector3(-0.5f, 0.5f, -0.5f), new Vector3(0.5f, 0.5f, -0.5f),
            new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(0.5f, -0.5f, 0.5f), new Vector3(-0.5f, 0.5f, 0.5f), new Vector3(0.5f, 0.5f, 0.5f),
        };

        void Reset() { keys = new List<Vector3>(BoxCorners); }
        void OnEnable() { if (!s_all.Contains(this)) s_all.Add(this); _ownerKnown = false; }
        void OnDisable() { s_all.Remove(this); }
        void OnTransformParentChanged() { _ownerKnown = false; }

        /// <summary>The planes of the convex body around the keys (mask space) and their number; rebuilt when the keys change.</summary>
        public Vector4[] ConvexPlanes(out int count)
        {
            int h = keys != null ? keys.Count : 0;
            if (keys != null) for (int i = 0; i < keys.Count; i++) h = unchecked(h * 31 + keys[i].GetHashCode());
            if (h != _keysHash) { _keysHash = h; _planeCount = SplatMaskSet.ConvexPlanes(keys, _planes); }
            count = _planeCount;
            return _planes;
        }

        /// <summary>True when this mask acts on <paramref name="r"/>.</summary>
        public bool ActsOn(UniversalGaussianRenderer r)
        {
            if (targets != null && targets.Count > 0)
            {
                for (int i = 0; i < targets.Count; i++) if (targets[i] == r) return true;
                return false;
            }
            if (!_ownerKnown) { _owner = GetComponentInParent<UniversalGaussianRenderer>(); _ownerKnown = true; }
            return _owner == null || _owner == r;
        }

        /// <summary>Fills <paramref name="set"/> with the masks that act on <paramref name="r"/> (whose data-to-world matrix is <paramref name="toWorld"/>).</summary>
        public static void Collect(UniversalGaussianRenderer r, Matrix4x4 toWorld, SplatMaskSet set)
        {
            set.Begin();
            for (int i = 0; i < s_all.Count; i++)
            {
                SplatMask m = s_all[i];
                if (m == null || !m.isActiveAndEnabled || !m.ActsOn(r)) continue;
                Matrix4x4 dataToMask = m.transform.worldToLocalMatrix * toWorld;
                if (m.shape == SplatMaskShape.Convex) { int n; Vector4[] p = m.ConvexPlanes(out n); set.Add(m.shape, m.mode, dataToMask, m.feather, p, n); }
                else set.Add(m.shape, m.mode, dataToMask, m.feather);
            }
            set.End();
        }

        /// <summary>True when any mask is enabled (a renderer without masks skips the collection).</summary>
        public static bool Any { get { return s_all.Count > 0; } }
    }
}
