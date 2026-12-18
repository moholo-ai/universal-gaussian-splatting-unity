// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// Chunked, quantised PLY ("compressed PLY"). A regular binary PLY whose vertex element holds
    /// four packed uint32 per gaussian and whose chunk element holds the bounds of each run of
    /// 256 gaussians:
    ///   packed_position  11/10/11 bits, lerped between the chunk's position bounds
    ///   packed_scale     11/10/11 bits, lerped between the chunk's log-scale bounds
    ///   packed_rotation  2 bits = which of (w, x, y, z) was dropped, then 3 x 10 bits
    ///   packed_color     8/8/8/8 bits r, g, b, opacity (linear); rgb optionally lerped between chunk bounds
    /// An optional "sh" element carries the rest coefficients as bytes covering -4..4.
    /// The frame is that of the source PLY.
    /// </summary>
    public static class CompressedPly
    {
        public static bool IsCompressed(PlyHeader h)
        {
            var chunk = h.Find("chunk"); var v = h.Find("vertex");
            return chunk != null && v != null && v.Find("packed_position") != null;
        }

        public static IGaussianSource Load(PlyHeader h, byte[] data, SplatLoadOptions options)
        {
            const string F = "Compressed PLY";
            if (h.Format != PlyHeader.Encoding.BinaryLittleEndian) throw new SplatFormatException(F + ": only little-endian binary files exist in this layout.");
            PlyHeader.Element ce = h.Find("chunk"), ve = h.Find("vertex"), se = h.Find("sh");
            SplatLoaderRegistry.CheckCount(F, ve.Count, 16, data.Length - h.BodyOffset, options);
            int n = (int)ve.Count;
            long chunks = ((long)n + 255) / 256;
            if (ce.Count < chunks) throw new SplatFormatException(F + ": " + ce.Count + " chunks cannot hold " + n + " gaussians (need " + chunks + ").");
            var cr = new PlyElementReader(h, ce, data);
            var vr = new PlyElementReader(h, ve, data);
            string[] names = { "min_x", "min_y", "min_z", "max_x", "max_y", "max_z", "min_scale_x", "min_scale_y", "min_scale_z", "max_scale_x", "max_scale_y", "max_scale_z" };
            int[] cc = new int[12];
            for (int i = 0; i < 12; i++) { cc[i] = cr.Column(names[i]); if (cc[i] < 0) throw new SplatFormatException(F + ": the chunk element lacks '" + names[i] + "'."); }
            string[] cnames = { "min_r", "min_g", "min_b", "max_r", "max_g", "max_b" };
            int[] col = new int[6]; bool hasColorBounds = true;
            for (int i = 0; i < 6; i++) { col[i] = cr.Column(cnames[i]); if (col[i] < 0) hasColorBounds = false; }
            int cp = vr.Column("packed_position"), crot = vr.Column("packed_rotation"), csc = vr.Column("packed_scale"), ccol = vr.Column("packed_color");
            if (cp < 0 || crot < 0 || csc < 0 || ccol < 0) throw new SplatFormatException(F + ": the vertex element lacks one of the packed properties.");

            int fileRest = 0; PlyElementReader sr = null;
            if (se != null)
            {
                if (se.Count < n) throw new SplatFormatException(F + ": the sh element has fewer rows than the vertex element.");
                sr = new PlyElementReader(h, se, data);
                int props = 0; while (sr.Column("f_rest_" + props) >= 0) props++;
                fileRest = props / 3;
            }
            int fileDegree = fileRest >= 15 ? 3 : fileRest >= 8 ? 2 : fileRest >= 3 ? 1 : 0;
            int degree = Math.Min(fileDegree, Math.Max(0, options.MaxShDegree));
            int keep = GaussianFrame.RestCoeffCount(degree);
            int[] shCols = new int[keep * 3];
            for (int k = 0; k < keep; k++) for (int c = 0; c < 3; c++) shCols[k * 3 + c] = sr.Column("f_rest_" + (c * fileRest + k));

            var f = new GaussianFrame(n, degree);
            float[] b = new float[18];
            const float Sqrt2 = 1.4142135623730951f;
            for (int i = 0; i < n; i++)
            {
                if ((i & 255) == 0)
                {
                    int chunk = i >> 8;
                    for (int k = 0; k < 12; k++) b[k] = cr.Float(chunk, cc[k]);
                    if (hasColorBounds) for (int k = 0; k < 6; k++) b[12 + k] = cr.Float(chunk, col[k]);
                }
                int p = i * 3, q = i * 4;
                uint pp = vr.UInt(i, cp), ps = vr.UInt(i, csc), pr = vr.UInt(i, crot), pc = vr.UInt(i, ccol);
                float tx = (pp >> 21) / 2047f, ty = ((pp >> 11) & 1023) / 1023f, tz = (pp & 2047) / 2047f;
                f.Positions[p] = b[0] * (1 - tx) + b[3] * tx; f.Positions[p + 1] = b[1] * (1 - ty) + b[4] * ty; f.Positions[p + 2] = b[2] * (1 - tz) + b[5] * tz;
                tx = (ps >> 21) / 2047f; ty = ((ps >> 11) & 1023) / 1023f; tz = (ps & 2047) / 2047f;
                f.Scales[p] = (float)Math.Exp(b[6] * (1 - tx) + b[9] * tx);
                f.Scales[p + 1] = (float)Math.Exp(b[7] * (1 - ty) + b[10] * ty);
                f.Scales[p + 2] = (float)Math.Exp(b[8] * (1 - tz) + b[11] * tz);

                float ra = (((pr >> 20) & 1023) / 1023f - 0.5f) * Sqrt2, rb = (((pr >> 10) & 1023) / 1023f - 0.5f) * Sqrt2, rc = ((pr & 1023) / 1023f - 0.5f) * Sqrt2;
                float m = (float)Math.Sqrt(Math.Max(0f, 1f - ra * ra - rb * rb - rc * rc));
                float w, x, y, z;
                switch (pr >> 30)
                {
                    case 0: w = m; x = ra; y = rb; z = rc; break;
                    case 1: w = ra; x = m; y = rb; z = rc; break;
                    case 2: w = ra; x = rb; y = m; z = rc; break;
                    default: w = ra; x = rb; y = rc; z = m; break;
                }
                f.Rotations[q] = x; f.Rotations[q + 1] = y; f.Rotations[q + 2] = z; f.Rotations[q + 3] = w;

                float r = (pc >> 24) / 255f, g = ((pc >> 16) & 255) / 255f, bl = ((pc >> 8) & 255) / 255f;
                if (hasColorBounds)
                {
                    r = b[12] * (1 - r) + b[15] * r; g = b[13] * (1 - g) + b[16] * g; bl = b[14] * (1 - bl) + b[17] * bl;
                }
                f.ShDc[p] = (r - 0.5f) / GaussianFrame.ShC0; f.ShDc[p + 1] = (g - 0.5f) / GaussianFrame.ShC0; f.ShDc[p + 2] = (bl - 0.5f) / GaussianFrame.ShC0;
                f.Opacities[i] = (pc & 255) / 255f;

                if (keep > 0)
                {
                    long o = (long)i * keep * 3;
                    for (int k = 0; k < keep * 3; k++)
                    {
                        uint v = sr.UInt(i, shCols[k]);
                        float nrm = v == 0 ? 0f : v >= 255 ? 1f : (v + 0.5f) / 256f;
                        f.ShRest[o + k] = (nrm - 0.5f) * 8f;
                    }
                }
            }
            int repaired = f.Sanitize();
            var src = new StaticGaussianSource(f, F, hasColorBounds ? "" : "no chunk colour bounds");
            src.Info.RepairedCount = repaired;
            return src;
        }
    }
}
