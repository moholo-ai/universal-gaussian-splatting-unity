// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Globalization;
using System.Text;
using Moholo.UniversalGaussianSplatting;

#if UNITY_5_3_OR_NEWER
// Players can load this package without any scene or core reference to its assembly.
// Make UnityLinker inspect the startup callback even in a stripped IL2CPP build.
[assembly: UnityEngine.Scripting.AlwaysLinkAssembly]
#endif

namespace Moholo.ExampleDots
{
    public sealed class DotsPlugin : ISplatPlugin
    {
        const string Signature = "ORBIT ";
        public string Id => "co.moholo.splats.example";
        public string Version => "1.0.0-pre.3";
        public int ApiVersion => 1;
        public string Name => "Orbit Dots";
        public string[] Extensions => new[] { ".orbitdots" };

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
#if UNITY_5_3_OR_NEWER
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
#endif
        public static void Install() => SplatPlugins.Register(new DotsPlugin());

        public int Probe(byte[] head, int length, string fileName)
        {
            return length >= Signature.Length && Encoding.ASCII.GetString(head, 0, Signature.Length) == Signature ? 100 : 0;
        }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            if (storage is ISplatStreamStorage stream && stream.MainLength > 64)
                throw new SplatFormatException("Orbit file exceeds 64 bytes.");
            byte[] data = storage.ReadMain();
            if (data.Length > 64 || Probe(data, data.Length, storage.MainName) == 0 ||
                !int.TryParse(Encoding.ASCII.GetString(data, Signature.Length, data.Length - Signature.Length).Trim(),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int n) ||
                n < 1 || n > Math.Min(8192, options.MaxSplats))
                throw new SplatFormatException("Expected ORBIT followed by a count from 1 to 8192 within the loader limit.");
            return new OrbitSource(n);
        }
    }

    sealed class OrbitSource : IGaussianSource, IFrameAddressable
    {
        public GaussianSourceInfo Info { get; }
        public OrbitSource(int count)
        {
            Info = new GaussianSourceInfo { Format = "Orbit Dots", FrameRate = 30, FrameCount = 120, MaxCount = count };
        }

        public GaussianFrame OpenFrame(double seconds) =>
            DecodeFrame((int)(Math.Min(Info.Duration, Math.Max(0, seconds)) * Info.FrameRate));

        public GaussianFrame DecodeFrame(int index)
        {
            var frame = new GaussianFrame(Info.MaxCount, 0);
            double phase = Math.Max(0, Math.Min(Info.FrameCount - 1, index)) * 2 * Math.PI / Info.FrameCount;
            for (int i = 0; i < frame.Count; ++i)
            {
                int p = i * 3;
                double a = i * 2 * Math.PI / frame.Count;
                double radius = 1 + 0.25 * Math.Cos(5 * a + phase);
                frame.Positions[p] = (float)(radius * Math.Cos(a));
                frame.Positions[p + 1] = (float)(radius * Math.Sin(a));
                frame.Positions[p + 2] = (float)(0.4 * Math.Sin(5 * a + phase));
                frame.Opacities[i] = 0.92f;
                frame.Rotations[i * 4 + 3] = 1;
                for (int c = 0; c < 3; ++c)
                {
                    frame.Scales[p + c] = 0.035f;
                    frame.ShDc[p + c] = (float)(0.46 * Math.Cos(a + phase + c * 2 * Math.PI / 3) / GaussianFrame.ShC0);
                }
            }
            return frame;
        }

        public void Dispose() { }
    }
}
