// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// A splat file imported into the project. It keeps the original file bytes (whatever the
    /// format) plus what the importer learned about them, so the asset previews in the editor,
    /// ships in builds and is decoded by the same loaders as a file opened at run time.
    /// </summary>
    public sealed class GaussianSplatAsset : ScriptableObject
    {
        [SerializeField, HideInInspector] byte[] data;
        [SerializeField] string fileName = "";
        [SerializeField] string format = "";
        [SerializeField] int count;
        [SerializeField] int shDegree;
        [SerializeField] int frameCount = 1;
        [SerializeField] bool antialiased;
        [SerializeField] Bounds bounds;
        [SerializeField] Bounds coreBounds;
        [SerializeField] string notes = "";

        /// <summary>The file exactly as it was imported.</summary>
        public byte[] Data { get { return data; } }
        public string FileName { get { return fileName; } }
        public string Format { get { return format; } }
        public int Count { get { return count; } }
        public int ShDegree { get { return shDegree; } }
        public int FrameCount { get { return frameCount; } }
        public bool Antialiased { get { return antialiased; } }
        /// <summary>Bounds of all gaussian centres, in the data's own space.</summary>
        public Bounds Bounds { get { return bounds; } }
        /// <summary>Bounds of the bulk of the scene, in the data's own space.</summary>
        public Bounds CoreBounds { get { return coreBounds; } }
        public string Notes { get { return notes; } }
        public long ByteSize { get { return data != null ? data.LongLength : 0; } }

        /// <summary>Fills the asset from a file's bytes. Throws SplatFormatException when the bytes cannot be opened.</summary>
        public void SetFile(string name, byte[] bytes)
        {
            using (IGaussianSource src = SplatLoaderRegistry.Open(name, bytes))
            {
                GaussianFrame f = src.OpenFrame(0);
                float ax, ay, az, bx, by, bz;
                f.ComputeBounds(out ax, out ay, out az, out bx, out by, out bz);
                bounds = new Bounds(new Vector3((ax + bx) * 0.5f, (ay + by) * 0.5f, (az + bz) * 0.5f), new Vector3(bx - ax, by - ay, bz - az));
                f.ComputeCoreBounds(0.02f, 0.98f, out ax, out ay, out az, out bx, out by, out bz);
                coreBounds = new Bounds(new Vector3((ax + bx) * 0.5f, (ay + by) * 0.5f, (az + bz) * 0.5f), new Vector3(bx - ax, by - ay, bz - az));
                format = src.Info.Format; count = f.Count; shDegree = f.ShDegree; frameCount = src.Info.FrameCount;
                antialiased = src.Info.Antialiased; notes = src.Info.Notes;
            }
            fileName = name; data = bytes;
        }
    }
}
