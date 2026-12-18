// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// A complete format module in one file, to copy and adapt. It adds an invented format ("EXG1")
// to the player through the same public extension points every built-in and every separately
// distributed format uses. A real module would call its own decoder (managed or native, open or
// proprietary) where this one reads plain floats.
//
//   file layout of the example:  "EXG1"  int32 frames  int32 count  float32 fps
//                                then per frame, per gaussian: x y z  radius  r g b  opacity   (8 floats)
using System;
using Moholo.UniversalGaussianSplatting;

namespace Moholo.UniversalGaussianSplatting.Samples.CustomFormat
{
    /// <summary>1. The loader: says "this is mine" and opens it.</summary>
    public sealed class ExampleLoader : ISplatLoader
    {
        public string Name { get { return "Example EXG1"; } }
        public string[] Extensions { get { return new[] { ".exg" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            return headLength >= 4 && head[0] == 'E' && head[1] == 'X' && head[2] == 'G' && head[3] == '1' ? 100 : 0;
        }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            byte[] d = storage.ReadMain();
            var r = new ByteReader(d);             // bounds-checked: any overrun becomes a SplatFormatException
            r.Skip(4);
            int frames = r.I32(), count = r.I32(); float fps = r.F32();
            if (frames < 1) throw new SplatFormatException("EXG1: the file declares no frames.");
            // never trust a count before checking that the bytes are there
            SplatLoaderRegistry.CheckCount("EXG1", (long)count * frames, 32, r.Remaining, options);
            return new ExampleSource(d, r.Pos, frames, count, fps);
        }

        /// <summary>
        /// 2. Registration. Runs when the assembly loads, in the editor and in players; nothing else to set up.
        /// A module that streams from a URL also calls SplatUrlOpeners.Register here.
        /// </summary>
#if UNITY_5_3_OR_NEWER
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
#endif
        public static void Register()
        {
            SplatLoaderRegistry.Register(new ExampleLoader());
        }
    }

    /// <summary>
    /// 3. The source: frames in the player's common convention (see GaussianFrame). Implementing
    /// IFrameAddressable as well lets the player decode several frames ahead of the playhead in parallel.
    /// </summary>
    public sealed class ExampleSource : IGaussianSource, IFrameAddressable
    {
        readonly byte[] _d; readonly int _at, _frames, _count;
        GaussianFrame _current;
        public GaussianSourceInfo Info { get; private set; }

        public ExampleSource(byte[] data, int offset, int frames, int count, float fps)
        {
            _d = data; _at = offset; _frames = frames; _count = count;
            Info = new GaussianSourceInfo { Format = "Example EXG1", FrameCount = frames, FrameRate = frames > 1 ? fps : 0, MaxCount = count, ShDegree = 0 };
        }

        public GaussianFrame DecodeFrame(int index)
        {
            index = Math.Max(0, Math.Min(_frames - 1, index));
            var f = new GaussianFrame(_count, 0);
            int o = _at + index * _count * 32;
            for (int i = 0; i < _count; i++, o += 32)
            {
                f.Positions[i * 3] = Bits.F32(_d, o); f.Positions[i * 3 + 1] = Bits.F32(_d, o + 4); f.Positions[i * 3 + 2] = Bits.F32(_d, o + 8);
                float radius = Bits.F32(_d, o + 12);
                f.Scales[i * 3] = f.Scales[i * 3 + 1] = f.Scales[i * 3 + 2] = radius;             // linear scale
                f.Rotations[i * 4 + 3] = 1f;                                                     // unit quaternion (x, y, z, w)
                for (int c = 0; c < 3; c++) f.ShDc[i * 3 + c] = (Bits.F32(_d, o + 16 + c * 4) - 0.5f) / GaussianFrame.ShC0;   // colour -> SH degree 0
                f.Opacities[i] = Bits.F32(_d, o + 28);                                           // linear 0..1
            }
            f.Sanitize();                                                                        // makes broken values harmless
            return f;
        }

        public GaussianFrame OpenFrame(double timeSeconds)
        {
            int index = Info.FrameRate > 0 ? (int)Math.Floor(timeSeconds * Info.FrameRate + 1e-6) : 0;
            return _current = DecodeFrame(index);
        }

        public void Dispose() { _current = null; }
    }
}
