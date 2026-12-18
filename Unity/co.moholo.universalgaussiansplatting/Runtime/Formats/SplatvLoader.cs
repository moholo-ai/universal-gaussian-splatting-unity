// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using Moholo.UniversalGaussianSplatting.Codecs;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// ".splatv": gaussians that move over a short normalised time span. A small header (magic,
    /// JSON length, JSON chunk list) is followed by 64 bytes per gaussian:
    ///   position 3 x float32; rotation w, x, y, z and linear scale as half floats; colour RGBA
    ///   bytes; nine half-float motion coefficients (velocity, then quadratic, then cubic term per
    ///   axis); four half-float rotation rates; the centre and width of the gaussian's time window.
    /// At time t: dt = t - centre; position follows the cubic polynomial in dt, rotation moves
    /// linearly, opacity is scaled by exp(-(dt / width)^2).
    /// Experimental: the format has no written specification; the assignment of the motion terms
    /// and the playback length follow the format's reference viewer as far as it could be read.
    /// </summary>
    public sealed class SplatvLoader : ISplatLoader
    {
        const uint Magic = 0x674B;
        /// <summary>The file stores normalised time 0..1; this is how long one pass takes on playback.</summary>
        public const double DurationSeconds = 2.0;
        public const double FramesPerSecond = 30.0;

        public string Name { get { return ".splatv"; } }
        public string[] Extensions { get { return new[] { ".splatv" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            if (headLength < 12 || Bits.U32(head, 0) != Magic) return 0;
            return fileName.EndsWith(".splatv", StringComparison.OrdinalIgnoreCase) || head[8] == '[' ? 85 : 0;
        }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            byte[] d = storage.ReadMain();
            var r = new ByteReader(d);
            if (r.U32() != Magic) throw new SplatFormatException(".splatv: wrong signature.");
            long jsonLength = r.U32();
            r.Need(jsonLength);
            JsonValue chunks = Json.Parse(d, r.Pos, (int)jsonLength, ".splatv header");
            r.Skip(jsonLength);
            if (!chunks.IsArray) throw new SplatFormatException(".splatv: the header is not a chunk list.");
            for (int i = 0; i < chunks.Count; i++)
            {
                long size = chunks[i]["size"].AsLong(-1);
                if (size < 0 || size > r.Remaining) throw new SplatFormatException(".splatv: a chunk runs past the end of the file (truncated).");
                if (chunks[i]["type"].AsString("") == "splat")
                {
                    if (size % 64 != 0) throw new SplatFormatException(".splatv: incomplete gaussian in the splat chunk.");
                    long count = size / 64;
                    SplatLoaderRegistry.CheckCount(".splatv", count, 64, size, options);
                    return new SplatvSource(d, r.Pos, (int)count);
                }
                r.Skip(size);
            }
            throw new SplatFormatException(".splatv: the file has no splat chunk.");
        }
    }

    sealed class SplatvSource : IGaussianSource, IFrameAddressable
    {
        /// <summary>One frame into a new object, so frames can be decoded ahead in parallel.</summary>
        public GaussianFrame DecodeFrame(int index)
        {
            var f = new GaussianFrame(_n, 0);
            Array.Copy(_frame.Scales, f.Scales, _n * 3); Array.Copy(_frame.ShDc, f.ShDc, _n * 3);
            int frames = Math.Max(1, Info.FrameCount);
            Evaluate(f, ((index % frames + frames) % frames + 0.5) / frames);
            return f;
        }

        readonly byte[] _d; readonly int _at, _n;
        readonly GaussianFrame _frame;
        readonly object _lock = new object();
        public GaussianSourceInfo Info { get; private set; }

        public SplatvSource(byte[] data, int offset, int count)
        {
            _d = data; _at = offset; _n = count;
            _frame = new GaussianFrame(count, 0);
            for (int i = 0; i < count; i++)
            {
                int o = offset + i * 64, p = i * 3;
                // static attributes: scale and colour
                _frame.Scales[p] = Half(o + 20); _frame.Scales[p + 1] = Half(o + 22); _frame.Scales[p + 2] = Half(o + 24);
                for (int k = 0; k < 3; k++) _frame.ShDc[p + k] = (_d[o + 28 + k] / 255f - 0.5f) / GaussianFrame.ShC0;
            }
            Info = new GaussianSourceInfo
            {
                Format = ".splatv", FrameCount = (int)(SplatvLoader.DurationSeconds * SplatvLoader.FramesPerSecond), FrameRate = SplatvLoader.FramesPerSecond,
                MaxCount = count, ShDegree = 0, Notes = "experimental; normalised time played over " + SplatvLoader.DurationSeconds + " s",
            };
            Evaluate(_frame, 0);
        }

        float Half(int o) { return Bits.HalfToSingle(Bits.U16(_d, o)); }

        void Evaluate(GaussianFrame f, double t)
        {
            for (int i = 0; i < _n; i++)
            {
                int o = _at + i * 64, p = i * 3, q = i * 4;
                float centre = Half(o + 60), width = Half(o + 62);
                float dt = (float)t - centre, dt2 = dt * dt, dt3 = dt2 * dt;
                for (int k = 0; k < 3; k++)
                    f.Positions[p + k] = Bits.F32(_d, o + k * 4) + Half(o + 32 + k * 2) * dt + Half(o + 38 + k * 2) * dt2 + Half(o + 44 + k * 2) * dt3;
                float w = Half(o + 12) + Half(o + 52) * dt, x = Half(o + 14) + Half(o + 54) * dt, y = Half(o + 16) + Half(o + 56) * dt, z = Half(o + 18) + Half(o + 58) * dt;
                f.Rotations[q] = x; f.Rotations[q + 1] = y; f.Rotations[q + 2] = z; f.Rotations[q + 3] = w;
                float fade = width > 1e-6f ? (float)Math.Exp(-(dt / width) * (dt / width)) : (Math.Abs(dt) < 1e-6f ? 1f : 0f);
                f.Opacities[i] = _d[o + 31] / 255f * fade;
            }
            f.Sanitize();
        }

        public GaussianFrame OpenFrame(double timeSeconds)
        {
            double t = timeSeconds / SplatvLoader.DurationSeconds;
            t -= Math.Floor(t);
            lock (_lock) { Evaluate(_frame, t); return _frame; }
        }

        public void Dispose() { }
    }
}
