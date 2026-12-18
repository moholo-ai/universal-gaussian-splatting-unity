// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Runtime.InteropServices;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Lays a frame out as texture pages every graphics tier can sample with an integer fetch
    /// (no structured buffers, so the same data path works without compute shaders).
    ///
    ///   Positions  float32 RGBA   xyz = position
    ///   Scales     half    RGBA   xyz = linear scale
    ///   Rotations  half    RGBA   xyzw unit quaternion
    ///   Colors     half    RGBA   rgb = SH degree-0 coefficient, a = opacity
    ///   Sh         half    RGBA   per gaussian, TexelsForDegree(its own degree) texels: the rest coefficients
    ///                             as a flat run of floats (coefficient-major r,g,b), zero padded
    /// Packed gaussian i lives at texel (i % Width, i / Width); SH texel j at (j % ShWidth, j / ShWidth).
    /// Gaussians are packed in SH degree groups (0, 1, 2, 3); see GroupCount and GroupShBase.
    ///
    /// SH data larger than one texture is cut into pages of <see cref="ShPageRows"/> rows each (see <see cref="ShPages"/>):
    /// SH row r is row r % ShPageRows of page r / ShPageRows. Only the view pass reads more than one page.
    /// </summary>
    public sealed class SplatPacking
    {
        /// <summary>Gaussians, and the size of the per-gaussian textures.</summary>
        public int Count, Width, Height;
        /// <summary>Highest SH degree present, and the size of the SH data (ShHeight = rows of all pages together).</summary>
        public int ShDegree, ShWidth, ShHeight;
        /// <summary>Rows per SH page; every page but the last has exactly this many. Equal to ShHeight when there is one page.</summary>
        public int ShPageRows;
        /// <summary>Texel data, ready for upload: positions as floats, everything else as half floats. Sh is the first SH page.</summary>
        public float[] Positions;
        public ushort[] Scales, Rotations, Colors, Sh;
        /// <summary>The SH pages (ShWidth x rows x 4 halves each), null when there is no SH data. ShPages[0] is <see cref="Sh"/>.</summary>
        public ushort[][] ShPages;
        /// <summary>Bounds of the centres (min x, y, z, max x, y, z) and of the bulk of the scene; computed here so the render thread does not have to.</summary>
        public float[] Bounds = new float[6], CoreBounds = new float[6];
        /// <summary>
        /// Set by a player for the packing of a still source: it is uploaded once and never written again, so the renderer
        /// may drop its own copy of the texel data after the upload (for a large scene that copy is several gigabytes).
        /// </summary>
        public bool UploadOnce;
        /// <summary>
        /// Texel data in unmanaged memory instead of the arrays (Positions, Scales, Rotations, Colors, Sh and ShPages are then
        /// null). A still scene packed straight from its file is stored so: the managed heap of the engines does not give
        /// memory back to the system, so gigabytes held there would stay with the process after the upload, while this is
        /// freed as soon as the renderer has uploaded it. <see cref="ToManaged"/> copies it into arrays.
        /// </summary>
        public SplatNativeData Native;

        /// <summary>Largest count one renderer draws without the view pass: that draw order is kept in a float texture, which holds integers exactly up to 2^24.</summary>
        public const int MaxCount = 16776960;
        /// <summary>Largest count one renderer draws with the view pass (32-byte view records in one buffer of less than 2 GB).</summary>
        public const int MaxViewPassCount = 64000000;
        /// <summary>Texels of one SH page when the SH data is cut into pages: 1 GiB of half floats, inside every graphics API's resource limit.</summary>
        public const long MaxPageTexels = 1L << 27;

        public static int TexelsForDegree(int degree)
        {
            int floats = GaussianFrame.RestCoeffCount(degree) * 3;
            return (floats + 3) / 4;
        }

        /// <summary>False when <see cref="CoreBounds"/> was not computed (frames of an animation after the first).</summary>
        public bool HasCoreBounds = true;

        /// <summary>
        /// Gaussians per SH degree. The packed order is degree 0 first, then 1, 2, 3, so every group is one contiguous
        /// index range that a renderer evaluates with a kernel of exactly that degree. Without per-gaussian degrees the
        /// whole frame is one group and the packed order is the frame's order.
        /// </summary>
        public int[] GroupCount = new int[4];
        /// <summary>First SH texel of each degree group; a gaussian of degree d takes TexelsForDegree(d) texels.</summary>
        public int[] GroupShBase = new int[4];
        /// <summary>
        /// Centres in packed order (3 floats each) when packing reordered the gaussians, else null (the frame's own
        /// positions are in packed order). A CPU depth sort must use the packed order.
        /// </summary>
        public float[] SortPositions;
        /// <summary>
        /// The per-gaussian degrees this packing was ordered by (the caller's array, by reference), or null when the
        /// packed order is the frame's order. Two packings with the same array have the same order.
        /// </summary>
        public byte[] OrderedBy;
        /// <summary>
        /// Spatial packing (still scenes packed from their file, see <see cref="SpatialDirect"/>): SpatialOrder[k] is the source
        /// gaussian packed k-th among all gaussians before the split into degree groups, else null. Consecutive packed gaussians
        /// are then near each other, which lets a renderer bound and skip whole runs of them.
        /// </summary>
        public int[] SpatialOrder;
        /// <summary>Consecutive packed gaussians grouped with their bounds (spatial packings only), for culling whole groups at once.</summary>
        public SplatClusters Clusters;

        /// <summary>A source that packs itself (IDirectPackSource) packs in spatial order inside each degree group. On by default.</summary>
        public static bool SpatialDirect = true;
        /// <summary>Smallest count packed in spatial order (smaller scenes gain nothing from it).</summary>
        public const int SpatialMinCount = 256;

        /// <summary>Number of SH pages (0 without SH data).</summary>
        public int ShPageCount { get { return ShPages != null ? ShPages.Length : Native != null && Native.ShPages != null ? Native.ShPages.Length : 0; } }

        /// <summary>
        /// Width of the per-gaussian textures for <paramref name="count"/> gaussians: <paramref name="preferred"/>, doubled
        /// while the rows would not fit a texture (a texture of 2048 x 16384 holds 33.5 million). Small scenes are unchanged.
        /// </summary>
        public static int WidthFor(long count, int preferred, int maxTextureSize)
        {
            int w = Math.Max(1, Math.Min(preferred, maxTextureSize));
            while ((count + w - 1) / w > maxTextureSize && (long)w * 2 <= maxTextureSize) w *= 2;
            return w;
        }

        static bool FitTexels(long texels, int maxTextureSize, out int w, out int h)
        {
            w = 1; while (w < maxTextureSize && w < 8192 && (long)w * w < texels) w <<= 1;
            if (w > maxTextureSize) w = maxTextureSize;
            long rows = (texels + w - 1) / w;
            h = (int)Math.Max(1, Math.Min(rows, int.MaxValue));
            return rows <= maxTextureSize;
        }

        // one texture when it fits (exactly the layout of earlier versions); otherwise pages, when the caller can read them
        static bool FitSh(long texels, int maxTextureSize, int maxPages, out int w, out int h, out int pageRows)
        {
            bool one = FitTexels(texels, maxTextureSize, out w, out h);
            pageRows = h;
            // one texture when that is all the caller can draw (the layout of earlier versions), or when it is at most a page
            if (one && (maxPages <= 1 || texels <= MaxPageTexels)) return true;
            if (maxPages <= 1) return false;
            pageRows = (int)Math.Max(1, Math.Min(maxTextureSize, MaxPageTexels / w));
            long pages = ((long)h + pageRows - 1) / pageRows;
            return pages <= maxPages;
        }

        /// <summary>Where the gaussians and their SH texels go: the result of the degree-cap search of Pack.</summary>
        sealed class Layout
        {
            public int N, Width, Rows, Cap, Degree, ShWidth, ShHeight, ShPageRows;
            public long Texels, ShTexels;
            public int[] Count = new int[4], ShBase = new int[4], GroupStart = new int[4];
            public byte[] Own;
            public int[] Order;     // spatial order (source gaussian of every position before the split into degree groups), or null
            public bool Permuted;
        }

        static Layout Plan(int n, int frameDegree, byte[] own, int width, int maxTextureSize, int maxShDegree, int maxShPages, int maxCount)
        {
            if (width <= 0 || width > maxTextureSize) throw new ArgumentOutOfRangeException(nameof(width));
            if (n > maxCount)
                throw new SplatFormatException("One renderer draws up to " + maxCount + " gaussians on this device; the source has " + n + ". Split the scene or thin it.");
            long rows = Math.Max(1, ((long)n + width - 1) / width);
            if (rows > maxTextureSize)
                throw new SplatFormatException("This device's largest texture (" + maxTextureSize + ") holds " + ((long)width * maxTextureSize) +
                    " gaussians per renderer; the source has " + n + ".");
            var L = new Layout { N = n, Width = width, Rows = (int)rows, Texels = (long)width * rows, Own = own };
            // degree of every gaussian: its own when the frame says so, never above what the frame stores or the caller wants
            int cap = n > 0 ? Math.Max(0, Math.Min(3, Math.Min(frameDegree, maxShDegree))) : 0;
            int[] count = L.Count, shBase = L.ShBase;
            int shWidth = 0, shHeight = 0, pageRows = 0; long shTexels = 0;
            for (; ; cap--)
            {
                Array.Clear(count, 0, 4);
                if (own == null) count[cap] = n;
                else for (int i = 0; i < n; i++) count[Math.Min(own[i], cap)]++;
                shTexels = 0;
                for (int d = 0; d < 4; d++) { shBase[d] = (int)Math.Min(shTexels, int.MaxValue); shTexels += (long)count[d] * TexelsForDegree(d); }
                if (shTexels == 0) { shWidth = shHeight = pageRows = 0; break; }
                if (FitSh(shTexels, maxTextureSize, maxShPages, out shWidth, out shHeight, out pageRows)) break;
                // the SH data does not fit this device: lower the ceiling and try again (cap 0 always ends the loop)
            }
            int degree = 0; for (int d = 3; d > 0; d--) if (count[d] > 0) { degree = d; break; }
            L.Cap = cap; L.Degree = degree; L.ShWidth = shWidth; L.ShHeight = shHeight; L.ShPageRows = pageRows; L.ShTexels = shTexels;
            L.Permuted = own != null && count[degree] != n;
            for (int d = 1; d < 4; d++) L.GroupStart[d] = L.GroupStart[d - 1] + count[d - 1];
            return L;
        }

        static int PagesOf(Layout L) { return L.ShTexels > 0 ? (L.ShHeight + L.ShPageRows - 1) / L.ShPageRows : 0; }

        static long PageLength(Layout L, int page)
        {
            int rows = Math.Min(L.ShPageRows, L.ShHeight - page * L.ShPageRows);
            return (long)L.ShWidth * rows * 4;
        }

        static bool Fits(SplatPacking p, Layout L)
        {
            if (p == null || p.Positions == null || p.Positions.Length != L.Texels * 4) return false;
            int pages = PagesOf(L);
            if (p.ShPageCount != pages) return false;
            for (int k = 0; k < pages; k++) if (p.ShPages[k] == null || p.ShPages[k].LongLength != PageLength(L, k)) return false;
            return true;
        }

        static long[] PageLengths(Layout L)
        {
            var lengths = new long[PagesOf(L)];
            for (int k = 0; k < lengths.Length; k++) lengths[k] = PageLength(L, k);
            return lengths;
        }

        // native: the texels in unmanaged memory; the caller then writes all four components of every texel below L.N in the
        // four per-gaussian blocks, so only the texels after them are cleared (the SH pages are cleared whole)
        // shWritten (native only): the caller also writes every SH half of every gaussian's texels, padding included, so only
        // the SH halves after the last group are cleared
        static SplatPacking Allocate(Layout L, SplatPacking reuse, bool native = false, bool shWritten = false)
        {
            SplatPacking p = reuse;
            if (native)
            {
                p = new SplatPacking();
                p.Native = SplatNativeData.Allocate(L.Texels, PageLengths(L), L.N, shWritten ? L.ShTexels * 4 : 0);
            }
            else if (!Fits(p, L))
            {
                p = new SplatPacking();
                p.Positions = new float[L.Texels * 4];
                p.Scales = new ushort[L.Texels * 4];
                p.Rotations = new ushort[L.Texels * 4];
                p.Colors = new ushort[L.Texels * 4];
                int pages = PagesOf(L);
                p.ShPages = pages > 0 ? new ushort[pages][] : null;
                for (int k = 0; k < pages; k++) p.ShPages[k] = new ushort[PageLength(L, k)];
                p.Sh = pages > 0 ? p.ShPages[0] : null;
            }
            p.Count = L.N; p.Width = L.Width; p.Height = L.Rows;
            p.ShWidth = L.ShWidth; p.ShHeight = L.ShHeight; p.ShPageRows = L.ShPageRows; p.ShDegree = L.Degree;
            Array.Copy(L.Count, p.GroupCount, 4); Array.Copy(L.ShBase, p.GroupShBase, 4);
            // never recycled: the renderer hands these centres to a sort that may still be running when this packing is reused
            p.SortPositions = L.Permuted ? new float[(long)L.N * 3] : null;
            p.OrderedBy = L.Permuted ? L.Own : null;
            return p;
        }

        // source gaussian of every packed slot (the inverse of Slots), or null when slot j holds gaussian j
        static int[] Sources(Layout L)
        {
            if (!L.Permuted) return null;
            int groups = 0; for (int d = 0; d < 4; d++) if (L.Count[d] > 0) groups++;
            if (L.Order != null && groups <= 1) return L.Order; // one degree group: the spatial order is the slot order
            var source = new int[L.N]; var next = (int[])L.GroupStart.Clone();
            if (L.Order != null)
                for (int k = 0; k < L.N; k++) { int i = L.Order[k]; source[next[L.Own != null ? Math.Min(L.Own[i], L.Cap) : L.Cap]++] = i; }
            else for (int i = 0; i < L.N; i++) source[next[Math.Min(L.Own[i], L.Cap)]++] = i;
            return source;
        }

        // packed slot of every gaussian: stable inside a degree group
        static int[] Slots(Layout L)
        {
            if (!L.Permuted) return null;
            int n = L.N;
            var slot = new int[n];
            int[] order = L.Order; byte[] own = L.Own; int cap = L.Cap;
            // on several threads over consecutive parts of the order: each part counts its gaussians per degree group, the
            // parts' cursors run group by group, then every part writes its slots in order (the one-thread result exactly)
            int parts = Math.Max(1, Math.Min(Math.Min(DepthSorter.MaxThreads, 16), n / 65536));
            int per = (n + parts - 1) / parts;
            var cursor = new int[parts * 4];
            if (own != null)
                PartsFor(parts, t =>
                {
                    int from = t * per, to = Math.Min(n, from + per);
                    for (int k = from; k < to; k++) cursor[t * 4 + Math.Min(own[order != null ? order[k] : k], cap)]++;
                });
            else for (int t = 0; t < parts; t++) cursor[t * 4 + cap] = Math.Max(0, Math.Min(n, (t + 1) * per) - t * per);
            for (int d = 0; d < 4; d++)
            {
                int at = L.GroupStart[d];
                for (int t = 0; t < parts; t++) { int c = cursor[t * 4 + d]; cursor[t * 4 + d] = at; at += c; }
            }
            PartsFor(parts, t =>
            {
                int from = t * per, to = Math.Min(n, from + per);
                int b = t * 4;
                if (order != null && own == null) { int next = cursor[b + cap]; for (int k = from; k < to; k++) slot[order[k]] = next++; }
                else
                    for (int k = from; k < to; k++)
                    {
                        int i = order != null ? order[k] : k;
                        slot[i] = cursor[b + (own != null ? Math.Min(own[i], cap) : cap)]++;
                    }
            });
            return slot;
        }

        /// <summary>
        /// Moves texel data held in <see cref="Native"/> into the arrays (and frees the unmanaged memory). For tools and tests;
        /// the renderer uploads from either.
        /// </summary>
        public void ToManaged()
        {
            SplatNativeData n = Native;
            if (n == null) return;
            Positions = new float[n.Texels * 4]; Scales = new ushort[n.Texels * 4]; Rotations = new ushort[n.Texels * 4]; Colors = new ushort[n.Texels * 4];
            n.CopyOut(n.Positions, Positions); n.CopyOut(n.Scales, Scales); n.CopyOut(n.Rotations, Rotations); n.CopyOut(n.Colors, Colors);
            ShPages = n.ShPages.Length > 0 ? new ushort[n.ShPages.Length][] : null;
            for (int k = 0; k < n.ShPages.Length; k++) { ShPages[k] = new ushort[n.ShPageHalves[k]]; n.CopyOut(n.ShPages[k], ShPages[k]); }
            Sh = ShPages != null ? ShPages[0] : null;
            Native = null;
            n.Dispose();
        }

        /// <summary>The array and index of SH half <paramref name="half"/> (texel * 4 + component).</summary>
        ushort[] ShAt(long half, out long index)
        {
            long perPage = (long)ShWidth * ShPageRows * 4;
            int page = perPage > 0 ? (int)(half / perPage) : 0;
            index = half - page * perPage;
            return ShPages[page];
        }

        /// <summary>Writes one gaussian of a frame to packed slot j; d = its degree in this packing, shTexel = its first SH texel.</summary>
        static void PackRow(GaussianFrame f, int i, SplatPacking p, int j, int d, int srcRest, long shTexel)
        {
            float[] pos = p.Positions, sortPos = p.SortPositions; ushort[] sc = p.Scales, ro = p.Rotations, co = p.Colors;
            long s = (long)i * 3, q = (long)i * 4, t = (long)j * 4;
            pos[t] = f.Positions[s]; pos[t + 1] = f.Positions[s + 1]; pos[t + 2] = f.Positions[s + 2];
            if (sortPos != null) { long o = (long)j * 3; sortPos[o] = f.Positions[s]; sortPos[o + 1] = f.Positions[s + 1]; sortPos[o + 2] = f.Positions[s + 2]; }
            sc[t] = Bits.SingleToHalf(f.Scales[s]); sc[t + 1] = Bits.SingleToHalf(f.Scales[s + 1]); sc[t + 2] = Bits.SingleToHalf(f.Scales[s + 2]);
            ro[t] = Bits.SingleToHalf(f.Rotations[q]); ro[t + 1] = Bits.SingleToHalf(f.Rotations[q + 1]);
            ro[t + 2] = Bits.SingleToHalf(f.Rotations[q + 2]); ro[t + 3] = Bits.SingleToHalf(f.Rotations[q + 3]);
            co[t] = Bits.SingleToHalf(f.ShDc[s]); co[t + 1] = Bits.SingleToHalf(f.ShDc[s + 1]); co[t + 2] = Bits.SingleToHalf(f.ShDc[s + 2]);
            co[t + 3] = Bits.SingleToHalf(f.Opacities[i]);
            if (d > 0)
            {
                int keep = GaussianFrame.RestCoeffCount(d) * 3;
                long src = (long)i * srcRest, dst;
                ushort[] sh = p.ShAt(shTexel * 4, out dst);
                if (dst + keep <= sh.LongLength) for (int k = 0; k < keep; k++) sh[dst + k] = Bits.SingleToHalf(f.ShRest[src + k]);
                else for (int k = 0; k < keep; k++) { long at; ushort[] page = p.ShAt(shTexel * 4 + k, out at); page[at] = Bits.SingleToHalf(f.ShRest[src + k]); }
            }
        }

        /// <summary>PackRow for a packing whose texels are in unmanaged memory.</summary>
        static unsafe void PackRowNative(GaussianFrame f, int i, SplatPacking p, int j, int d, int srcRest, long shTexel)
        {
            SplatNativeData nd = p.Native;
            float* pos = (float*)nd.Positions; ushort* sc = (ushort*)nd.Scales, ro = (ushort*)nd.Rotations, co = (ushort*)nd.Colors;
            float[] sortPos = p.SortPositions;
            long s = (long)i * 3, q = (long)i * 4, t = (long)j * 4;
            // all four components (the memory is not cleared below the last gaussian, see Allocate)
            pos[t] = f.Positions[s]; pos[t + 1] = f.Positions[s + 1]; pos[t + 2] = f.Positions[s + 2]; pos[t + 3] = 0f;
            if (sortPos != null) { long o = (long)j * 3; sortPos[o] = f.Positions[s]; sortPos[o + 1] = f.Positions[s + 1]; sortPos[o + 2] = f.Positions[s + 2]; }
            sc[t] = Bits.SingleToHalf(f.Scales[s]); sc[t + 1] = Bits.SingleToHalf(f.Scales[s + 1]); sc[t + 2] = Bits.SingleToHalf(f.Scales[s + 2]); sc[t + 3] = 0;
            ro[t] = Bits.SingleToHalf(f.Rotations[q]); ro[t + 1] = Bits.SingleToHalf(f.Rotations[q + 1]);
            ro[t + 2] = Bits.SingleToHalf(f.Rotations[q + 2]); ro[t + 3] = Bits.SingleToHalf(f.Rotations[q + 3]);
            co[t] = Bits.SingleToHalf(f.ShDc[s]); co[t + 1] = Bits.SingleToHalf(f.ShDc[s + 1]); co[t + 2] = Bits.SingleToHalf(f.ShDc[s + 2]);
            co[t + 3] = Bits.SingleToHalf(f.Opacities[i]);
            if (d > 0)
            {
                int keep = GaussianFrame.RestCoeffCount(d) * 3;
                long src = (long)i * srcRest;
                ushort* run = p.NativeShRun(shTexel * 4, keep);
                if (run != null) { float[] rest = f.ShRest; for (int k = 0; k < keep; k++) run[k] = Bits.SingleToHalf(rest[src + k]); }
                else for (int k = 0; k < keep; k++) *p.NativeShAt(shTexel * 4 + k) = Bits.SingleToHalf(f.ShRest[src + k]);
            }
        }

        /// <summary>The address of SH halves [half, half + count) when they lie in one page, else null.</summary>
        unsafe ushort* NativeShRun(long half, int count)
        {
            long perPage = (long)ShWidth * ShPageRows * 4;
            int page = perPage > 0 ? (int)(half / perPage) : 0;
            long at = half - page * perPage;
            if (perPage > 0 && at + count > perPage) return null;
            return (ushort*)Native.ShPages[page] + at;
        }

        unsafe ushort* NativeShAt(long half)
        {
            long perPage = (long)ShWidth * ShPageRows * 4;
            int page = perPage > 0 ? (int)(half / perPage) : 0;
            return (ushort*)Native.ShPages[page] + (half - page * perPage);
        }

        static long ShTexelOf(Layout L, int j, int d)
        {
            return (long)L.ShBase[d] + (long)(j - L.GroupStart[d]) * TexelsForDegree(d);
        }

        static void Finish(SplatPacking p, GaussianFrame centres, bool coreBounds, float[] core = null)
        {
            long t = SplatLoadProfile.Now;
            // clusters only pay off in spatial order (an animation's frames keep the source order and are packed every frame)
            p.Clusters = p.SpatialOrder != null ? BuildClusters(p) : null;
            t = SplatLoadProfile.Mark(SplatLoadProfile.Stage.Clusters, t);
            centres.ComputeBounds(out p.Bounds[0], out p.Bounds[1], out p.Bounds[2], out p.Bounds[3], out p.Bounds[4], out p.Bounds[5]);
            p.HasCoreBounds = coreBounds;
            if (coreBounds && core != null) Array.Copy(core, p.CoreBounds, 6);
            else if (coreBounds) centres.ComputeCoreBounds(0.02f, 0.98f, out p.CoreBounds[0], out p.CoreBounds[1], out p.CoreBounds[2], out p.CoreBounds[3], out p.CoreBounds[4], out p.CoreBounds[5]);
            SplatLoadProfile.Mark(SplatLoadProfile.Stage.Bounds, t);
        }

        /// <summary>
        /// The gaussians in spatial order: returns idx with idx[k] = the gaussian that comes k-th. Morton order of the centres
        /// (12 bits per axis) on a grid that is linear over the bulk of the scene (<paramref name="core"/>: min x, y, z, max x,
        /// y, z) and logarithmic beyond it, so that far-away gaussians neither waste the grid nor collapse into one cell.
        /// Stable: gaussians in the same cell keep their order. Any count up to 2^26.
        /// </summary>
        public static unsafe int[] SpatialOrderOf(float[] centres, int n, float[] core)
        {
            const int AxisBits = 12, IndexBits = 26;
            if (n < 0 || n > (1 << IndexBits)) throw new ArgumentOutOfRangeException(nameof(n));
            var keys = new ulong[n];
            float[] mid = new float[3], inv = new float[3];
            for (int a = 0; a < 3; a++)
            {
                float lo = core[a], hi = core[3 + a];
                if (!(hi >= lo)) { lo = hi = 0f; }
                mid[a] = 0.5f * (lo + hi);
                float half = 0.5f * (hi - lo);
                inv[a] = half > 1e-20f ? 1f / half : 1f;
            }
            const float Range = 8f; // |u| up to 8: linear inside the core, 1 + ln|t| outside
            const float Cells = (1 << AxisBits) - 1;
            SplatParallel.For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    ulong code = 0;
                    for (int a = 0; a < 3; a++)
                    {
                        float t = (centres[(long)i * 3 + a] - mid[a]) * inv[a];
                        float u = t;
                        if (float.IsNaN(t)) u = 0f;
                        else if (t > 1f) u = 1f + (float)Math.Log(t);
                        else if (t < -1f) u = -1f - (float)Math.Log(-t);
                        u = Math.Max(-Range, Math.Min(Range, u));
                        uint q = (uint)((u + Range) * (Cells / (2f * Range)) + 0.5f);
                        if (q > (uint)Cells) q = (uint)Cells;
                        code |= SpreadBits(q) << a;
                    }
                    keys[i] = (code << IndexBits) | (uint)i;
                }
            });
            // least-significant-digit radix sort on the code bits only (the index below them keeps it stable). Each pass runs on
            // several threads over consecutive parts: every part counts its digits, the offsets run digit by digit and part by
            // part, and every part then writes its keys in their order, so the result is the one-thread result exactly.
            var tmp = new ulong[n];
            const int Digits = 1 << AxisBits;
            int parts = Math.Max(1, Math.Min(Math.Min(DepthSorter.MaxThreads, 16), n / 65536));
            int per = (n + parts - 1) / Math.Max(1, parts);
            var counts = new int[parts][];
            for (int t = 0; t < parts; t++) counts[t] = new int[Digits];
            for (int shift = IndexBits; shift < IndexBits + 3 * AxisBits; shift += AxisBits)
            {
                ulong[] src = keys, dst = tmp; int sh = shift;
                PartsFor(parts, t =>
                {
                    int[] c = counts[t]; Array.Clear(c, 0, Digits);
                    int from = t * per, to = Math.Min(n, from + per);
                    // pointer loops: the same counts, without a bounds check per key (the Mono player's code was 2-3x slower)
                    fixed (ulong* ks = src) fixed (int* cs = c)
                        for (int i = from; i < to; i++) cs[(int)((ks[i] >> sh) & (Digits - 1))]++;
                });
                int sum = 0, nonEmpty = 0;
                for (int d = 0; d < Digits; d++)
                {
                    int all = 0;
                    for (int t = 0; t < parts; t++) { int c = counts[t][d]; counts[t][d] = sum + all; all += c; }
                    if (all > 0) nonEmpty++;
                    sum += all;
                }
                if (nonEmpty <= 1) continue; // every key has the same digit: the pass would not move anything
                PartsFor(parts, t =>
                {
                    int[] c = counts[t];
                    int from = t * per, to = Math.Min(n, from + per);
                    fixed (ulong* ks = src) fixed (ulong* kd = dst) fixed (int* cs = c)
                        for (int i = from; i < to; i++) { ulong k = ks[i]; kd[cs[(int)((k >> sh) & (Digits - 1))]++] = k; }
                });
                keys = dst; tmp = src;
            }
            var idx = new int[n];
            ulong[] sorted = keys;
            SplatParallel.For(n, (from, to) => { fixed (ulong* ks = sorted) fixed (int* ix = idx) for (int i = from; i < to; i++) ix[i] = (int)(ks[i] & ((1ul << IndexBits) - 1)); });
            return idx;
        }

        // body(t) for t in [0, parts), on several threads when there is more than one part
        static void PartsFor(int parts, Action<int> body)
        {
            if (parts <= 1) { body(0); return; }
            try { System.Threading.Tasks.Parallel.For(0, parts, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = parts }, body); }
            catch (AggregateException e)
            {
                Exception inner = e.Flatten().InnerException;
                if (inner != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
                throw;
            }
        }

        // the bits of v (up to 21) to every third bit
        static ulong SpreadBits(uint v)
        {
            ulong x = v & 0x1FFFFFu;
            x = (x | (x << 32)) & 0x1F00000000FFFFul;
            x = (x | (x << 16)) & 0x1F0000FF0000FFul;
            x = (x | (x << 8)) & 0x100F00F00F00F00Ful;
            x = (x | (x << 4)) & 0x10C30C30C30C30C3ul;
            x = (x | (x << 2)) & 0x1249249249249249ul;
            return x;
        }

        /// <summary>
        /// Packs a frame. <paramref name="reuse"/> may be an older packing whose arrays are no longer needed: when the layout
        /// matches, they are written again instead of allocating (an animation otherwise allocates a full set per frame).
        /// Large frames are packed on several threads. A frame with per-gaussian SH degrees is packed in degree groups.
        /// </summary>
        /// <param name="degrees">Per-gaussian SH degrees to use instead of the frame's own <see cref="GaussianFrame.ShDegrees"/> (for degrees a player derived itself).</param>
        /// <param name="maxShPages">How many SH pages the caller can draw (1 = one texture, as without the view pass).</param>
        /// <param name="maxCount">Largest count the caller can draw (<see cref="MaxCount"/> without the view pass).</param>
        /// <param name="spatial">Pack in spatial order inside each degree group (still scenes: lets the renderer skip whole groups of gaussians outside the view); off when <see cref="SpatialDirect"/> is.</param>
        public static SplatPacking Pack(GaussianFrame f, int width, int maxTextureSize, int maxShDegree, SplatPacking reuse = null, bool coreBounds = true, byte[] degrees = null,
                                        int maxShPages = 1, int maxCount = MaxCount, bool spatial = false)
        {
            if (f == null) throw new ArgumentNullException(nameof(f));
            int n = f.Count;
            byte[] own = degrees != null && degrees.Length >= n ? degrees : f.ShDegrees != null && f.ShDegrees.Length >= n ? f.ShDegrees : null;
            Layout L = Plan(n, f.ShDegree, own, width, maxTextureSize, maxShDegree, maxShPages, maxCount);
            float[] core = null;
            if (spatial && SpatialDirect && n >= SpatialMinCount)
            {
                core = new float[6];
                f.ComputeCoreBounds(0.02f, 0.98f, out core[0], out core[1], out core[2], out core[3], out core[4], out core[5]);
                L.Order = SpatialOrderOf(f.Positions, n, core);
                L.Permuted = true;
            }
            SplatPacking p = Allocate(L, reuse);
            p.SpatialOrder = L.Order;
            int[] slot = Slots(L);
            int srcRest = GaussianFrame.RestCoeffCount(f.ShDegree) * 3;
            SplatParallel.For(n, (a, b) =>
            {
                for (int i = a; i < b; i++)
                {
                    int j = slot != null ? slot[i] : i;
                    int d = own != null ? Math.Min(own[i], L.Cap) : L.Degree;
                    PackRow(f, i, p, j, d, srcRest, d > 0 ? ShTexelOf(L, j, d) : 0);
                }
            });
            Finish(p, f, coreBounds, core);
            return p;
        }

        // clusters of the packed order: centres from SortPositions (present for every permuted packing), scales from the texels
        static unsafe SplatClusters BuildClusters(SplatPacking p)
        {
            if (p.SortPositions == null) return null;
            if (p.Native != null) return SplatClusters.Build(p.SortPositions, (ushort*)p.Native.Scales, p.GroupCount);
            fixed (ushort* sc = p.Scales) return SplatClusters.Build(p.SortPositions, sc, p.GroupCount);
        }

        /// <summary>
        /// A packer for a source whose centres (and per-gaussian SH degrees) were read before its rows: the final layout and the
        /// spatial order are known first, so every row is packed straight into its final slot and no working layout is copied
        /// out again. Pieces may come in any order, from several threads. The result equals <see cref="Incremental"/>'s, and
        /// Pack's of the whole frame. The texels are in unmanaged memory (<see cref="SplatPacking.Native"/>).
        /// </summary>
        public sealed class Placed
        {
            readonly Layout _L;
            readonly SplatPacking _p;
            readonly int[] _slot;
            readonly byte[] _own;
            readonly GaussianFrame _centres;
            readonly float[] _core;

            /// <param name="centres">Count and Positions of the whole frame, in the source's order (sanitised).</param>
            /// <param name="degrees">Per-gaussian SH degrees when some gaussian is below <paramref name="shDegree"/>, else null.</param>
            /// <param name="spatial">Pack in spatial order inside each degree group (<see cref="SplatPacking.SpatialOrder"/>).</param>
            public Placed(GaussianFrame centres, int shDegree, byte[] degrees, int width, int maxTextureSize, int maxShDegree, int maxShPages, int maxCount, bool spatial)
            {
                int n = centres.Count;
                _centres = centres; _own = degrees;
                // the device's own limits first, with the errors a frame without per-gaussian degrees gives (as Incremental)
                Layout L = Plan(n, shDegree, null, width, maxTextureSize, maxShDegree, maxShPages, maxCount);
                if (degrees != null) L = Plan(n, shDegree, degrees, width, maxTextureSize, maxShDegree, maxShPages, maxCount);
                long t = SplatLoadProfile.Now;
                if (spatial && n >= SpatialMinCount)
                {
                    _core = new float[6];
                    centres.ComputeCoreBounds(0.02f, 0.98f, out _core[0], out _core[1], out _core[2], out _core[3], out _core[4], out _core[5]);
                    t = SplatLoadProfile.Mark(SplatLoadProfile.Stage.CoreBounds, t);
                    L.Order = SpatialOrderOf(centres.Positions, n, _core);
                    L.Permuted = true;
                    SplatLoadProfile.Mark(SplatLoadProfile.Stage.SpatialOrder, t);
                }
                _L = L;
                _slot = Slots(L);
                // every SH texel of every gaussian is written by Add (its padding halves as zeros): no clearing of the SH pages first
                _p = Allocate(L, null, true, true);
                _p.SpatialOrder = L.Order;
            }

            /// <summary>Writes gaussians [first, first + piece.Count) from a sanitised piece of the frame. Thread-safe for pieces that do not overlap.</summary>
            public unsafe void Add(GaussianFrame piece, int first)
            {
                int srcRest = GaussianFrame.RestCoeffCount(piece.ShDegree) * 3;
                Layout L = _L; int[] slot = _slot; byte[] own = _own;
                for (int i = 0; i < piece.Count; i++)
                {
                    int g = first + i, j = slot != null ? slot[g] : g;
                    int d = own != null ? Math.Min(own[g], L.Cap) : L.Degree;
                    long sh = d > 0 ? ShTexelOf(L, j, d) : 0;
                    PackRowNative(piece, i, _p, j, d, srcRest, sh);
                    if (d <= 0) continue;
                    int keep = GaussianFrame.RestCoeffCount(d) * 3, pad = TexelsForDegree(d) * 4 - keep;
                    for (int k = 0; k < pad; k++) *_p.NativeShAt(sh * 4 + keep + k) = 0;
                }
            }

            /// <summary>The finished packing (bounds and clusters added).</summary>
            public SplatPacking Finish()
            {
                SplatPacking.Finish(_p, _centres, true, _core);
                return _p;
            }
        }

        /// <summary>
        /// A packer that is fed a source in pieces (consecutive or not, from several threads) instead of a whole frame. It writes
        /// the layout Pack gives a frame of <paramref name="count"/> gaussians of degree <paramref name="shDegree"/> without
        /// per-gaussian degrees, with no limit on SH pages; <see cref="Finish"/> then re-lays it out for the device when
        /// per-gaussian degrees or the device's limits ask for another layout. The result equals Pack of the whole frame.
        /// </summary>
        public sealed class Incremental
        {
            readonly Layout _layout;
            readonly SplatPacking _p;
            readonly int _shDegree, _width, _maxTextureSize, _maxShDegree, _maxShPages, _maxCount;
            readonly byte[] _degrees;   // per gaussian when band detection is on, else null
            readonly float _tolerance;
            int _lower;                 // set when some gaussian can go below the frame's degree

            /// <param name="bandTolerance">Per-gaussian SH degrees as GaussianFrame.DetectShDegrees(bandTolerance) finds them; negative = none.</param>
            readonly bool _native, _spatial;

            /// <param name="native">Keep the texel data in unmanaged memory (<see cref="SplatPacking.Native"/>).</param>
            /// <param name="spatial">Pack in spatial order inside each degree group (<see cref="SplatPacking.SpatialOrder"/>); applied by Finish.</param>
            public Incremental(int count, int shDegree, int width, int maxTextureSize, int maxShDegree, float bandTolerance = -1f, int maxShPages = 1, int maxCount = MaxCount,
                               bool native = false, bool spatial = false)
            {
                _native = native; _spatial = spatial && count >= SpatialMinCount;
                _shDegree = shDegree; _width = width; _maxTextureSize = maxTextureSize; _maxShDegree = maxShDegree; _maxShPages = maxShPages; _maxCount = maxCount;
                _tolerance = bandTolerance;
                // fail early (count, texture rows) with the device's own limits; the working layout itself has no page limit
                Plan(count, shDegree, null, width, maxTextureSize, maxShDegree, maxShPages, maxCount);
                _layout = Plan(count, shDegree, null, width, maxTextureSize, maxShDegree, int.MaxValue, maxCount);
                _p = Allocate(_layout, null, native);
                _degrees = bandTolerance >= 0f && shDegree > 0 ? new byte[count] : null;
            }

            /// <summary>
            /// Writes gaussians [first, first + piece.Count) from a sanitised piece of the frame (GaussianFrame.Sanitize already
            /// applied). Thread-safe for pieces that do not overlap.
            /// </summary>
            public void Add(GaussianFrame piece, int first)
            {
                int srcRest = GaussianFrame.RestCoeffCount(piece.ShDegree) * 3;
                if (piece.ShDegree != _shDegree) throw new ArgumentException("piece degree");
                for (int i = 0; i < piece.Count; i++)
                {
                    int j = first + i, d = _layout.Degree;
                    if (_native) PackRowNative(piece, i, _p, j, d, srcRest, d > 0 ? ShTexelOf(_layout, j, d) : 0);
                    else PackRow(piece, i, _p, j, d, srcRest, d > 0 ? ShTexelOf(_layout, j, d) : 0);
                }
                if (_degrees != null && piece.DetectShDegrees(_tolerance, _degrees, first)) _lower = 1;
            }

            /// <summary>The finished packing, for the device's limits. <paramref name="centres"/>: Count and Positions of the whole frame, in order.</summary>
            public SplatPacking Finish(GaussianFrame centres, bool coreBounds = true)
            {
                byte[] own = _lower != 0 ? _degrees : null;
                Layout L = Plan(_layout.N, _shDegree, own, _width, _maxTextureSize, _maxShDegree, _maxShPages, _maxCount);
                float[] core = null;
                long t = SplatLoadProfile.Now;
                if (_spatial)
                {
                    // the bulk of the scene sets the grid of the spatial order (and is the packing's core bounds as well)
                    core = new float[6];
                    centres.ComputeCoreBounds(0.02f, 0.98f, out core[0], out core[1], out core[2], out core[3], out core[4], out core[5]);
                    t = SplatLoadProfile.Mark(SplatLoadProfile.Stage.CoreBounds, t);
                    L.Order = SpatialOrderOf(centres.Positions, L.N, core);
                    L.Permuted = true;
                    t = SplatLoadProfile.Mark(SplatLoadProfile.Stage.SpatialOrder, t);
                }
                SplatPacking u = _p, p;
                if (!L.Permuted && L.Cap == _layout.Cap && PagesOf(L) == PagesOf(_layout) && L.ShWidth == _layout.ShWidth && L.ShPageRows == _layout.ShPageRows) p = u;
                else
                {
                    // another layout: copy the halves (the same values Pack would write) into it; the working arrays go
                    if (_native) { p = Allocate(L, null, true); RelayNative(u, p, L, own, centres); u.Native.Dispose(); SplatLoadProfile.Mark(SplatLoadProfile.Stage.Relayout, t); p.SpatialOrder = L.Order; SplatPacking.Finish(p, centres, coreBounds, core); return p; }
                    p = Allocate(L, null);
                    int[] slot = Slots(L);
                    int uTexels = TexelsForDegree(_layout.Degree);
                    Layout UL = _layout;
                    SplatParallel.For(L.N, (a, b) =>
                    {
                        for (int i = a; i < b; i++)
                        {
                            int j = slot != null ? slot[i] : i;
                            long s = (long)i * 4, t = (long)j * 4;
                            Array.Copy(u.Positions, s, p.Positions, t, 4); Array.Copy(u.Scales, s, p.Scales, t, 4);
                            Array.Copy(u.Rotations, s, p.Rotations, t, 4); Array.Copy(u.Colors, s, p.Colors, t, 4);
                            if (p.SortPositions != null) { long o = (long)j * 3, c = (long)i * 3; p.SortPositions[o] = centres.Positions[c]; p.SortPositions[o + 1] = centres.Positions[c + 1]; p.SortPositions[o + 2] = centres.Positions[c + 2]; }
                            int d = own != null ? Math.Min(own[i], L.Cap) : L.Degree;
                            if (d <= 0) continue;
                            int keep = GaussianFrame.RestCoeffCount(d) * 3;
                            long from = (long)i * uTexels * 4, to = ShTexelOf(L, j, d) * 4;
                            for (int k = 0; k < keep; k++)
                            {
                                long ui, pi;
                                ushort[] src = u.ShAt(from + k, out ui), dst = p.ShAt(to + k, out pi);
                                dst[pi] = src[ui];
                            }
                        }
                    });
                }
                SplatLoadProfile.Mark(SplatLoadProfile.Stage.Relayout, t);
                p.SpatialOrder = L.Order;
                SplatPacking.Finish(p, centres, coreBounds, core);
                return p;
            }

            // Every packed slot is filled from its source gaussian (a gather: the writes run in order, which is several times
            // faster than writing each source gaussian to its slot). The same values as the scatter of the slots.
            unsafe void RelayNative(SplatPacking u, SplatPacking p, Layout L, byte[] own, GaussianFrame centres)
            {
                int[] source = Sources(L);
                int uTexels = TexelsForDegree(_layout.Degree);
                SplatNativeData a = u.Native, b = p.Native;
                float[] sortPos = p.SortPositions, cp = centres.Positions;
                SplatParallel.For(L.N, (from, to) =>
                {
                    long* pa = (long*)a.Positions, pb = (long*)b.Positions;
                    long* sa = (long*)a.Scales, sb = (long*)b.Scales, ra = (long*)a.Rotations, rb = (long*)b.Rotations, ca = (long*)a.Colors, cb = (long*)b.Colors;
                    int g = 0; // degree group of slot j
                    for (int j = from; j < to; j++)
                    {
                        int i = source != null ? source[j] : j;
                        // a texel: four floats = two longs, four halves = one long
                        long s = (long)i, t = (long)j;
                        pb[t * 2] = pa[s * 2]; pb[t * 2 + 1] = pa[s * 2 + 1];
                        sb[t] = sa[s]; rb[t] = ra[s]; cb[t] = ca[s];
                        if (sortPos != null) { long o = t * 3, c = s * 3; sortPos[o] = cp[c]; sortPos[o + 1] = cp[c + 1]; sortPos[o + 2] = cp[c + 2]; }
                        while (g < 3 && j >= L.GroupStart[g + 1]) g++;
                        int d = g; // the slots of degree group d hold the gaussians packed at degree d
                        if (d <= 0) continue;
                        int keep = GaussianFrame.RestCoeffCount(d) * 3;
                        long fromHalf = s * uTexels * 4, toHalf = ShTexelOf(L, j, d) * 4;
                        ushort* rs = u.NativeShRun(fromHalf, keep), rd = p.NativeShRun(toHalf, keep);
                        if (rs != null && rd != null) Buffer.MemoryCopy(rs, rd, keep * 2, keep * 2);
                        else for (int k = 0; k < keep; k++) *p.NativeShAt(toHalf + k) = *u.NativeShAt(fromHalf + k);
                    }
                });
            }
        }
    }

    /// <summary>
    /// Unmanaged, zero-filled memory for a packing's texel data (see <see cref="SplatPacking.Native"/>): the four per-gaussian
    /// blocks (Texels texels each: positions as four floats, the rest as four half floats) and the SH pages. Freed by
    /// Dispose, by <see cref="Free"/> block by block, or at the latest by the finaliser.
    /// </summary>
    public sealed unsafe class SplatNativeData : IDisposable
    {
        public IntPtr Positions, Scales, Rotations, Colors;
        public IntPtr[] ShPages;
        /// <summary>Texels of each per-gaussian block, and half floats of each SH page.</summary>
        public long Texels;
        public long[] ShPageHalves;

        public long PositionBytes { get { return Texels * 16; } }
        public long HalfBlockBytes { get { return Texels * 8; } }

        /// <param name="writtenTexels">The caller writes all of the first this many texels of the four per-gaussian blocks: only
        /// the texels after them are cleared.</param>
        /// <param name="writtenShHalves">The caller writes every one of the first this many SH halves (counted over the pages in
        /// order, padding included): only the halves after them are cleared. 0 = the SH pages are cleared whole.</param>
        public static SplatNativeData Allocate(long texels, long[] pageHalves, long writtenTexels = 0, long writtenShHalves = 0)
        {
            var n = new SplatNativeData { Texels = texels, ShPageHalves = pageHalves, ShPages = new IntPtr[pageHalves.Length] };
            long w = Math.Max(0, Math.Min(texels, writtenTexels));
            try
            {
                n.Positions = Block(texels * 16, w * 16); n.Scales = Block(texels * 8, w * 8); n.Rotations = Block(texels * 8, w * 8); n.Colors = Block(texels * 8, w * 8);
                long before = 0;
                for (int k = 0; k < pageHalves.Length; k++)
                {
                    long written = Math.Max(0, Math.Min(pageHalves[k], writtenShHalves - before));
                    n.ShPages[k] = Block(pageHalves[k] * 2, written * 2);
                    before += pageHalves[k];
                }
            }
            catch (OutOfMemoryException) { n.Dispose(); throw; }
            return n;
        }

        static IntPtr Block(long bytes, long keep)
        {
            IntPtr p = Marshal.AllocHGlobal(new IntPtr(Math.Max(16, bytes)));
            // zero it from byte 'keep' on, in parallel, 16 MB per piece (padding texels and SH tails must read as zero)
            const long Piece = 16L << 20;
            long clear = bytes - keep;
            int pieces = (int)((clear + Piece - 1) / Piece);
            SplatParallel.For(pieces, (a, b) =>
            {
                for (int k = a; k < b; k++)
                {
                    long at = keep + k * Piece, len = Math.Min(Piece, bytes - at);
                    new Span<byte>((byte*)p + at, (int)len).Clear();
                }
            });
            return p;
        }

        /// <summary>Frees one block (a field of this object) now and clears the field.</summary>
        public void Free(ref IntPtr block)
        {
            if (block != IntPtr.Zero) { Marshal.FreeHGlobal(block); block = IntPtr.Zero; }
        }

        internal void CopyOut(IntPtr block, float[] to)
        {
            float* src = (float*)block;
            for (long i = 0; i < to.LongLength; i++) to[i] = src[i];
        }

        internal void CopyOut(IntPtr block, ushort[] to)
        {
            ushort* src = (ushort*)block;
            for (long i = 0; i < to.LongLength; i++) to[i] = src[i];
        }

        public void Dispose()
        {
            Free(ref Positions); Free(ref Scales); Free(ref Rotations); Free(ref Colors);
            if (ShPages != null) for (int k = 0; k < ShPages.Length; k++) Free(ref ShPages[k]);
            GC.SuppressFinalize(this);
        }

        ~SplatNativeData() { Dispose(); }
    }
}
