// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>Static description of a source, available right after it is opened.</summary>
    public sealed class GaussianSourceInfo
    {
        /// <summary>Human-readable format name, e.g. "3DGS PLY".</summary>
        public string Format = "";
        /// <summary>Number of frames. 1 for a static source.</summary>
        public int FrameCount = 1;
        /// <summary>Frames per second of an animated source; 0 for a static one.</summary>
        public double FrameRate;
        /// <summary>Largest gaussian count any frame can report.</summary>
        public int MaxCount;
        /// <summary>SH degree of the data (0..3).</summary>
        public int ShDegree;
        /// <summary>Number of gaussians the loader had to repair (non-finite values and the like).</summary>
        public int RepairedCount;
        /// <summary>True when the file says it was trained with anti-aliasing (opacity compensation expected at render time).</summary>
        public bool Antialiased;
        /// <summary>Free-form notes from the loader (version, quirks handled).</summary>
        public string Notes = "";

        public double Duration { get { return FrameRate > 0 ? FrameCount / FrameRate : 0; } }
        public bool IsAnimated { get { return FrameCount > 1; } }
    }

    /// <summary>
    /// The one seam every renderer consumes. A file loader (static), a sequence, or an optional
    /// decoder module (animated / streamed) implements it. Implementations must be safe to call
    /// from a worker thread; the renderer never calls OpenFrame on the render thread.
    /// </summary>
    public interface IGaussianSource : IDisposable
    {
        GaussianSourceInfo Info { get; }

        /// <summary>
        /// Returns the frame that is current at <paramref name="timeSeconds"/>. The returned object
        /// stays valid until the next OpenFrame call or Dispose. Static sources return the same frame.
        /// </summary>
        GaussianFrame OpenFrame(double timeSeconds);
    }

    /// <summary>
    /// Optional capability of an animated source: any frame can be decoded on its own, from any
    /// thread, several at once. A player uses it to decode ahead of the playhead in parallel.
    /// </summary>
    public interface IFrameAddressable
    {
        /// <summary>Decodes one frame into a new object the caller owns. Thread-safe.</summary>
        GaussianFrame DecodeFrame(int index);
    }

    /// <summary>
    /// Opt in to position streaming. OpenFrame(0) and DecodeFrame must keep the same count and
    /// order and share immutable scales, rotations, opacity and colour arrays. Each pose supplies
    /// an immutable positions array. Return complete frames so devices without compute can use normal playback.
    /// </summary>
    public interface IPositionOnlySource : IGaussianSource, IFrameAddressable { }

    /// <summary>
    /// Optional capability of a still source: it writes its gaussians straight into the packed layout the renderer uploads,
    /// without building a <see cref="GaussianFrame"/> first. For a very large scene the frame (about 240 bytes per gaussian
    /// with full SH) would not fit in memory next to its packing. The result is the packing of OpenFrame(0).
    /// </summary>
    public interface IDirectPackSource
    {
        /// <summary>
        /// Packs the source as <see cref="SplatPacking.Pack"/> packs OpenFrame(0) with the same arguments and, when
        /// <paramref name="bandTolerance"/> is not negative, the degrees GaussianFrame.DetectShDegrees(bandTolerance) finds.
        /// <paramref name="centres"/> receives a frame that holds only Count and Positions (in the source's order).
        /// The texel data may be in unmanaged memory (<see cref="SplatPacking.Native"/>; the renderer frees it after uploading
        /// a packing marked UploadOnce, the finaliser otherwise). Thread-safe; throws SplatFormatException.
        /// </summary>
        SplatPacking PackDirect(int width, int maxTextureSize, int maxShDegree, float bandTolerance, int maxShPages, int maxCount, out GaussianFrame centres);
    }

    /// <summary>
    /// Optional stage between a source and the renderer (for example a rig that moves a head).
    /// The base package ships no deformer; optional modules provide them.
    /// </summary>
    public interface IGaussianDeformer : IDisposable
    {
        /// <summary>
        /// Writes the deformed version of <paramref name="input"/> into <paramref name="output"/>
        /// (same count; arrays are pre-allocated by the caller). Called on a worker thread.
        /// </summary>
        void Deform(GaussianFrame input, double timeSeconds, GaussianFrame output);
    }

    /// <summary>A source that holds exactly one frame.</summary>
    public sealed class StaticGaussianSource : IGaussianSource
    {
        readonly GaussianFrame _frame;
        public GaussianSourceInfo Info { get; private set; }

        public StaticGaussianSource(GaussianFrame frame, string format, string notes = "")
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            _frame = frame;
            Info = new GaussianSourceInfo
            {
                Format = format, FrameCount = 1, FrameRate = 0, MaxCount = frame.Count,
                ShDegree = frame.ShDegree, Notes = notes ?? "",
            };
        }

        public GaussianFrame OpenFrame(double timeSeconds) { return _frame; }
        public void Dispose() { }
    }
}
