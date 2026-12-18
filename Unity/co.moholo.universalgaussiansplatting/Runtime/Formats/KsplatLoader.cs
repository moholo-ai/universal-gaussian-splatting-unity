// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// ".ksplat": a 4096-byte main header, 1024-byte section headers, then per section the partial
    /// bucket lengths, the bucket centres and fixed-size gaussian records (centre, scale, rotation,
    /// colour, SH). Three compression levels:
    ///   0  float32 everywhere
    ///   1  centre as uint16 offsets from the bucket centre, half floats for scale / rotation / SH
    ///   2  as 1, SH as bytes between the header's min and max
    /// Scale is linear, rotation is stored (w, x, y, z), colour is RGBA bytes. SH is grouped per
    /// band with one block per colour channel. The frame is that of the source PLY.
    /// </summary>
    public sealed class KsplatLoader : ISplatLoader
    {
        const int MainHeader = 4096, SectionHeader = 1024;
        public string Name { get { return ".ksplat"; } }
        public string[] Extensions { get { return new[] { ".ksplat" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            if (!fileName.EndsWith(".ksplat", StringComparison.OrdinalIgnoreCase)) return 0;
            return 80;
        }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            const string F = ".ksplat";
            byte[] d = storage.ReadMain();
            if (d.Length < MainHeader) throw new SplatFormatException(F + ": the file is smaller than its header (truncated).");
            int major = d[0], minor = d[1];
            if (major != 0 || minor < 1) throw new SplatFormatException(F + ": unsupported version " + major + "." + minor + ".");
            long maxSections = Bits.U32(d, 4), sections = Bits.U32(d, 8), total = Bits.U32(d, 16);
            int level = Bits.U16(d, 20);
            if (level > 2) throw new SplatFormatException(F + ": unknown compression level " + level + ".");
            if (maxSections > 4096 || sections > maxSections) throw new SplatFormatException(F + ": implausible section count (file corrupt).");
            float shMin = Bits.F32(d, 36), shMax = Bits.F32(d, 40);
            if (shMin == 0f && shMax == 0f) { shMin = -1.5f; shMax = 1.5f; }
            long dataBase = MainHeader + maxSections * SectionHeader;
            if (dataBase > d.Length) throw new SplatFormatException(F + ": section headers run past the end of the file (truncated).");
            SplatLoaderRegistry.CheckCount(F, total, 0, 0, options);

            // first pass: validate the sections and find the common SH degree
            int fileDegree = 0; long counted = 0;
            for (int s = 0; s < sections; s++)
            {
                int h = MainHeader + s * SectionHeader;
                counted += Bits.U32(d, h);
                fileDegree = Math.Max(fileDegree, Bits.U16(d, h + 40));
            }
            if (fileDegree > 3) throw new SplatFormatException(F + ": invalid SH degree " + fileDegree + ".");
            SplatLoaderRegistry.CheckCount(F, counted, 0, 0, options);
            int degree = Math.Min(fileDegree, Math.Max(0, options.MaxShDegree));
            var f = new GaussianFrame((int)counted, degree);
            int keep = GaussianFrame.RestCoeffCount(degree);

            int outIndex = 0; long sectionStart = dataBase;
            for (int s = 0; s < sections; s++)
            {
                int h = MainHeader + s * SectionHeader;
                long count = Bits.U32(d, h), maxCount = Bits.U32(d, h + 4), bucketSize = Bits.U32(d, h + 8), bucketCount = Bits.U32(d, h + 12);
                float blockSize = Bits.F32(d, h + 16);
                int bucketBytes = Bits.U16(d, h + 20);
                long scaleRange = Bits.U32(d, h + 24), storage2 = Bits.U32(d, h + 28), fullBuckets = Bits.U32(d, h + 32), partialBuckets = Bits.U32(d, h + 36);
                int secDegree = Bits.U16(d, h + 40);
                if (secDegree > 3) throw new SplatFormatException(F + ": invalid SH degree in section " + s + ".");
                if (scaleRange == 0) scaleRange = level == 0 ? 1 : 32767;
                if (count > maxCount) throw new SplatFormatException(F + ": section " + s + " holds more gaussians than its capacity (file corrupt).");
                int shComps = GaussianFrame.RestCoeffCount(secDegree) * 3;
                int centreBytes = level == 0 ? 12 : 6, scaleBytes = level == 0 ? 12 : 6, rotBytes = level == 0 ? 16 : 8;
                int shCompBytes = level == 0 ? 4 : level == 1 ? 2 : 1;
                int bytesPer = centreBytes + scaleBytes + rotBytes + 4 + shComps * shCompBytes;
                long partialOff = sectionStart, bucketsOff = partialOff + partialBuckets * 4, recordsOff = bucketsOff + bucketCount * bucketBytes;
                if (recordsOff + count * bytesPer > d.Length || recordsOff < sectionStart)
                    throw new SplatFormatException(F + ": section " + s + " runs past the end of the file (truncated).");
                if (level > 0 && (bucketBytes < 12 || bucketSize == 0)) throw new SplatFormatException(F + ": section " + s + " has an invalid bucket layout.");
                if (fullBuckets + partialBuckets > bucketCount) throw new SplatFormatException(F + ": section " + s + " has inconsistent bucket counts.");
                float posScale = blockSize / 2f / scaleRange;

                long bucket = 0, leftInBucket = 0; long partialIndex = 0;
                float bx = 0, by = 0, bz = 0;
                for (long i = 0; i < count; i++, outIndex++)
                {
                    int r = (int)(recordsOff + i * bytesPer), p = outIndex * 3, q = outIndex * 4;
                    if (level == 0)
                    {
                        f.Positions[p] = Bits.F32(d, r); f.Positions[p + 1] = Bits.F32(d, r + 4); f.Positions[p + 2] = Bits.F32(d, r + 8);
                        f.Scales[p] = Bits.F32(d, r + 12); f.Scales[p + 1] = Bits.F32(d, r + 16); f.Scales[p + 2] = Bits.F32(d, r + 20);
                        f.Rotations[q + 3] = Bits.F32(d, r + 24); f.Rotations[q] = Bits.F32(d, r + 28); f.Rotations[q + 1] = Bits.F32(d, r + 32); f.Rotations[q + 2] = Bits.F32(d, r + 36);
                    }
                    else
                    {
                        if (leftInBucket == 0)
                        {
                            if (i < fullBuckets * bucketSize) { bucket = i / bucketSize; leftInBucket = bucketSize; }
                            else
                            {
                                if (partialIndex >= partialBuckets) throw new SplatFormatException(F + ": section " + s + " has more gaussians than its buckets hold (file corrupt).");
                                bucket = fullBuckets + partialIndex;
                                leftInBucket = Bits.U32(d, (int)(partialOff + partialIndex * 4));
                                partialIndex++;
                                if (leftInBucket == 0) { i--; outIndex--; continue; }
                            }
                            int bo = (int)(bucketsOff + bucket * bucketBytes);
                            bx = Bits.F32(d, bo); by = Bits.F32(d, bo + 4); bz = Bits.F32(d, bo + 8);
                        }
                        leftInBucket--;
                        f.Positions[p] = (Bits.U16(d, r) - scaleRange) * posScale + bx;
                        f.Positions[p + 1] = (Bits.U16(d, r + 2) - scaleRange) * posScale + by;
                        f.Positions[p + 2] = (Bits.U16(d, r + 4) - scaleRange) * posScale + bz;
                        f.Scales[p] = Bits.HalfToSingle(Bits.U16(d, r + 6)); f.Scales[p + 1] = Bits.HalfToSingle(Bits.U16(d, r + 8)); f.Scales[p + 2] = Bits.HalfToSingle(Bits.U16(d, r + 10));
                        f.Rotations[q + 3] = Bits.HalfToSingle(Bits.U16(d, r + 12)); f.Rotations[q] = Bits.HalfToSingle(Bits.U16(d, r + 14));
                        f.Rotations[q + 1] = Bits.HalfToSingle(Bits.U16(d, r + 16)); f.Rotations[q + 2] = Bits.HalfToSingle(Bits.U16(d, r + 18));
                    }
                    int c = r + centreBytes + scaleBytes + rotBytes;
                    for (int k = 0; k < 3; k++) f.ShDc[p + k] = (d[c + k] / 255f - 0.5f) / GaussianFrame.ShC0;
                    f.Opacities[outIndex] = d[c + 3] / 255f;
                    if (keep > 0 && secDegree > 0)
                    {
                        int sh = c + 4; long dst = (long)outIndex * keep * 3;
                        int useDegree = Math.Min(degree, secDegree);
                        // band b holds (2b+1) coefficients per channel, channels in blocks; bands follow each other
                        int bandBase = 0, coeffBase = 0;
                        for (int band = 1; band <= useDegree; band++)
                        {
                            int m = 2 * band + 1;
                            for (int ch = 0; ch < 3; ch++)
                                for (int k = 0; k < m; k++)
                                {
                                    int comp = bandBase + ch * m + k; float v;
                                    if (level == 0) v = Bits.F32(d, sh + comp * 4);
                                    else if (level == 1) v = Bits.HalfToSingle(Bits.U16(d, sh + comp * 2));
                                    else v = shMin + d[sh + comp] / 255f * (shMax - shMin);
                                    f.ShRest[dst + (coeffBase + k) * 3 + ch] = v;
                                }
                            bandBase += m * 3; coeffBase += m;
                        }
                    }
                }
                long step = storage2 > 0 ? storage2 : (recordsOff - sectionStart) + maxCount * bytesPer;
                sectionStart += step;
                if (sectionStart > d.Length && s + 1 < sections) throw new SplatFormatException(F + ": section " + (s + 1) + " starts past the end of the file (truncated).");
            }
            int repaired = f.Sanitize();
            var src = new StaticGaussianSource(f, Name, "compression level " + level + ", " + sections + " section(s)");
            src.Info.RepairedCount = repaired;
            return src;
        }
    }
}
