// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using Moholo.UniversalGaussianSplatting.Codecs;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// ".spz". Versions 1-3 are one gzip stream holding a 16-byte header and the attribute arrays;
    /// version 4 has a plain 32-byte header, a table of contents and one Zstandard frame per
    /// attribute. Attribute order: positions, alphas, colours, scales, rotations, SH.
    ///   position  v1: 3 half floats; v2+: 3 signed 24-bit fixed point / 2^fractionalBits
    ///   alpha     byte / 255 (linear opacity)
    ///   colour    DC = (byte / 255 - 0.5) / 0.15
    ///   scale     log scale = byte / 16 - 10
    ///   rotation  v1-2: x, y, z as byte / 127.5 - 1, w derived; v3+: 32-bit smallest-three
    ///   SH        (byte - 128) / 128, coefficient-major r, g, b
    /// The file frame is Y-up / Z-back; converted here to the common frame.
    /// </summary>
    public sealed class SpzLoader : ISplatLoader
    {
        const uint MagicNgsp = 0x5053474Eu;
        public string Name { get { return "SPZ"; } }
        public string[] Extensions { get { return new[] { ".spz" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            if (headLength >= 8 && Bits.U32(head, 0) == MagicNgsp) return 100;
            bool ext = fileName.EndsWith(".spz", StringComparison.OrdinalIgnoreCase);
            if (headLength >= 2 && head[0] == 0x1f && head[1] == 0x8b) return ext ? 90 : 20;
            return 0;
        }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            byte[] file = storage.ReadMain();
            var src = new StaticGaussianSource(Decode(file, 0, file.Length, options, out string notes, true), Name, notes);
            src.Info.Antialiased = notes.Contains("antialiased");
            return src;
        }

        /// <summary>Decodes an SPZ blob (also used for SPZ payloads embedded in other containers).</summary>
        public static GaussianFrame Decode(byte[] file, int offset, int length, SplatLoadOptions options, out string notes, bool toCommonFrame)
        {
            if (length < 16) throw new SplatFormatException("SPZ: the file is too small.");
            long maxBytes = (long)options.MaxSplats * 64 + 4096;
            int version, n, shDegree, fractionalBits, flags;
            byte[][] streams = new byte[6][];
            int[] at = new int[6];
            if (Bits.U32(file, offset) == MagicNgsp)
            {
                if (length < 32) throw new SplatFormatException("SPZ: truncated header.");
                var r = new ByteReader(file, offset, length);
                r.Skip(4); version = r.I32(); n = r.I32();
                shDegree = r.U8(); fractionalBits = r.U8(); flags = r.U8(); int numStreams = r.U8();
                long toc = r.U32();
                if (version != 4) throw new SplatFormatException("SPZ: version " + version + " is newer than this loader (knows 1-4). Update the package.");
                CheckHeader(n, shDegree, options);
                if (numStreams < 5 || numStreams > 16) throw new SplatFormatException("SPZ: unexpected stream count " + numStreams + ".");
                r.Seek(offset + toc);
                long[] comp = new long[numStreams], raw = new long[numStreams];
                for (int i = 0; i < numStreams; i++) { comp[i] = (long)r.U64(); raw[i] = (long)r.U64(); }
                long[] want = Sizes(version, n, shDegree);
                for (int i = 0; i < numStreams; i++)
                {
                    if (comp[i] < 0 || comp[i] > r.Remaining) throw new SplatFormatException("SPZ: a stream runs past the end of the file (truncated).");
                    if (i < 6)
                    {
                        if (raw[i] != want[i]) throw new SplatFormatException("SPZ: stream " + i + " declares " + raw[i] + " bytes, expected " + want[i] + ".");
                        streams[i] = raw[i] == 0 ? new byte[0] : Zstd.Decompress(file, r.Pos, (int)comp[i], raw[i], raw[i]);
                        if (streams[i].Length != want[i]) throw new SplatFormatException("SPZ: stream " + i + " is shorter than declared (file corrupt).");
                    }
                    r.Skip(comp[i]);
                }
                if (streams[5] == null) { if (want[5] != 0) throw new SplatFormatException("SPZ: the SH stream is missing."); streams[5] = new byte[0]; }
            }
            else
            {
                if (file[offset] != 0x1f || file[offset + 1] != 0x8b) throw new SplatFormatException("SPZ: not an SPZ file (no gzip or NGSP signature).");
                byte[] raw = Inflate.Gzip(file, offset, length, maxBytes);
                if (raw.Length < 16 || Bits.U32(raw, 0) != MagicNgsp) throw new SplatFormatException("SPZ: the decompressed data does not start with the SPZ signature.");
                version = (int)Bits.U32(raw, 4); n = (int)Bits.U32(raw, 8);
                shDegree = raw[12]; fractionalBits = raw[13]; flags = raw[14];
                if (version < 1 || version > 3) throw new SplatFormatException("SPZ: unsupported legacy version " + version + ".");
                CheckHeader(n, shDegree, options);
                long[] want = Sizes(version, n, shDegree);
                long pos = 16;
                for (int i = 0; i < 6; i++)
                {
                    if (pos + want[i] > raw.Length) throw new SplatFormatException("SPZ: the data ends before all " + n + " gaussians (file truncated).");
                    streams[i] = raw; at[i] = (int)pos; pos += want[i];
                }
            }
            if (fractionalBits > 30) throw new SplatFormatException("SPZ: invalid fractional bit count.");

            int fileRest = shDegree == 0 ? 0 : shDegree == 1 ? 3 : shDegree == 2 ? 8 : shDegree == 3 ? 15 : 24;
            int degree = Math.Min(Math.Min(shDegree, 3), Math.Max(0, options.MaxShDegree));
            int keep = GaussianFrame.RestCoeffCount(degree);
            var f = new GaussianFrame(n, degree);
            byte[] sp = streams[0], sa = streams[1], sc = streams[2], ss = streams[3], sr = streams[4], sh = streams[5];
            int op = at[0], oa = at[1], oc = at[2], os = at[3], or = at[4], oh = at[5];
            float posScale = 1f / (1 << fractionalBits);
            const float Sqrt12 = 0.70710678118654752f;
            // every gaussian converts on its own: large files are split across threads
            SplatParallel.For(n, (from, to) =>
            {
            for (int i = from; i < to; i++)
            {
                int p = i * 3, q = i * 4;
                if (version == 1)
                {
                    for (int k = 0; k < 3; k++) f.Positions[p + k] = Bits.HalfToSingle(Bits.U16(sp, op + i * 6 + k * 2));
                }
                else
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int o = op + i * 9 + k * 3;
                        int v = sp[o] | sp[o + 1] << 8 | sp[o + 2] << 16;
                        if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
                        f.Positions[p + k] = v * posScale;
                    }
                }
                f.Opacities[i] = sa[oa + i] / 255f;
                for (int k = 0; k < 3; k++)
                {
                    f.ShDc[p + k] = (sc[oc + p + k] / 255f - 0.5f) / 0.15f;
                    f.Scales[p + k] = (float)Math.Exp(ss[os + p + k] / 16f - 10f);
                }
                if (version >= 3)
                {
                    uint c = Bits.U32(sr, or + i * 4);
                    int largest = (int)(c >> 30);
                    float sum = 0;
                    for (int k = 3; k >= 0; k--)
                    {
                        if (k == largest) continue;
                        float v = Sqrt12 * (c & 511) / 511f;
                        if ((c & 512) != 0) v = -v;
                        c >>= 10;
                        f.Rotations[q + k] = v; sum += v * v;
                    }
                    f.Rotations[q + largest] = (float)Math.Sqrt(Math.Max(0f, 1f - sum));
                }
                else
                {
                    float x = sr[or + p] / 127.5f - 1f, y = sr[or + p + 1] / 127.5f - 1f, z = sr[or + p + 2] / 127.5f - 1f;
                    f.Rotations[q] = x; f.Rotations[q + 1] = y; f.Rotations[q + 2] = z;
                    f.Rotations[q + 3] = (float)Math.Sqrt(Math.Max(0f, 1f - x * x - y * y - z * z));
                }
                if (keep > 0)
                {
                    long src = (long)oh + (long)i * fileRest * 3, dst = (long)i * keep * 3;
                    for (int k = 0; k < keep * 3; k++) f.ShRest[dst + k] = (sh[src + k] - 128) / 128f;
                }
            }
            });
            if (toCommonFrame) Frames.FlipYZ(f);
            f.Sanitize();
            notes = "version " + version + ((flags & 1) != 0 ? "; antialiased" : "") + ((flags & 2) != 0 ? "; extension records ignored" : "") +
                    (shDegree > 3 ? "; SH degree " + shDegree + " reduced to 3" : "");
            return f;
        }

        static void CheckHeader(int n, int shDegree, SplatLoadOptions options)
        {
            if (shDegree > 4) throw new SplatFormatException("SPZ: invalid SH degree " + shDegree + ".");
            SplatLoaderRegistry.CheckCount("SPZ", n, 0, 0, options);
        }

        static long[] Sizes(int version, long n, int shDegree)
        {
            int rest = shDegree == 0 ? 0 : shDegree == 1 ? 3 : shDegree == 2 ? 8 : shDegree == 3 ? 15 : 24;
            return new[] { n * (version == 1 ? 6 : 9), n, n * 3, n * 3, n * (version >= 3 ? 4 : 3), n * rest * 3 };
        }
    }
}
