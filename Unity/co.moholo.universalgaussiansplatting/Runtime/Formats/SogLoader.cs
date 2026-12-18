// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using Moholo.UniversalGaussianSplatting.Codecs;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// SOG ("spatially ordered gaussians"): a meta.json plus lossless WebP images, either as loose
    /// files in a folder or zipped into one .sog file. Gaussian i is the pixel (i mod W, i / W) of
    /// every per-gaussian image. Three generations are read:
    ///   version 1 (no "version" key): per-attribute min/max ranges, opacity stored as a logit
    ///   version 2: 256-entry codebooks for scale and colour, smallest-three quaternion image
    ///   version 3: rotation as an exponential map in the RGB of quats.webp, squared opacity
    /// Positions are 16 bits per axis (two images) in a symmetric-log domain.
    /// </summary>
    public sealed class SogLoader : ISplatLoader
    {
        public string Name { get { return "SOG"; } }
        public string[] Extensions { get { return new[] { ".sog", ".json" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            string lower = fileName.ToLowerInvariant();
            if (ZipArchive.LooksLikeZip(head, headLength)) return lower.EndsWith(".sog") ? 95 : 0;
            if (lower.EndsWith("meta.json") || lower.EndsWith(".sog.json"))
            {
                string s = System.Text.Encoding.ASCII.GetString(head, 0, headLength);
                return s.Contains("\"means\"") ? 90 : 0;
            }
            return 0;
        }

        sealed class Img { public byte[] Px; public int W, H; }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            byte[] main = storage.ReadMain();
            long maxEntry = (long)options.MaxSplats * 8 + (64 << 20);
            if (ZipArchive.LooksLikeZip(main, main.Length))
            {
                var zip = new ZipArchive(main);
                string metaName = null;
                foreach (var e in zip.Entries)
                    if (e.Name == "meta.json" || e.Name.EndsWith("/meta.json")) { if (metaName == null || e.Name.Length < metaName.Length) metaName = e.Name; }
                if (metaName == null) throw new SplatFormatException("SOG: the archive has no meta.json.");
                storage = new ZipSplatStorage(zip, metaName, maxEntry);
                main = storage.ReadMain();
            }
            JsonValue meta = Json.Parse(main, 0, main.Length, "SOG meta.json");
            if (!meta.IsObject || !meta["means"].IsObject) throw new SplatFormatException("SOG: meta.json has no 'means' section.");
            int version = meta.Has("version") ? meta["version"].AsInt(-1) : 1;
            if (version < 1 || version > 3) throw new SplatFormatException("SOG: version " + meta["version"].AsDouble() + " is not supported (this loader knows 1-3). Update the package.");

            long maxPixels = (long)options.MaxSplats + (1 << 20);
            // the attribute images decode side by side (the files are read one after the other: a storage is not asked to be thread-safe)
            Img[] first = Images(storage, maxPixels, meta["means"]["files"][0], meta["means"]["files"][1], meta["scales"]["files"][0],
                                 meta["sh0"]["files"][0], meta["quats"]["files"][0]);
            Img ml = first[0], mu = first[1], sc = first[2], s0 = first[3], qt = first[4];
            long pixels = (long)ml.W * ml.H;
            Same(ml, mu, "means"); Same(ml, sc, "scales"); Same(ml, s0, "sh0"); Same(ml, qt, "quats");

            int n;
            if (version == 1)
            {
                n = meta["means"]["shape"][0].AsInt(-1);
                if (n < 0) n = (int)Math.Min(pixels, int.MaxValue);
            }
            else n = meta["count"].AsInt(-1);
            if (n < 0 || n > pixels) throw new SplatFormatException("SOG: meta.json declares " + n + " gaussians but the images hold " + pixels + ".");
            SplatLoaderRegistry.CheckCount("SOG", n, 0, 0, options);

            float[] mins = meta["means"]["mins"].AsFloatArray(), maxs = meta["means"]["maxs"].AsFloatArray();
            if (mins == null || maxs == null || mins.Length < 3 || maxs.Length < 3) throw new SplatFormatException("SOG: 'means' needs three mins and three maxs.");

            float[] scaleBook = null, colorBook = null, scMin = null, scMax = null, s0Min = null, s0Max = null;
            if (version == 1)
            {
                scMin = meta["scales"]["mins"].AsFloatArray(); scMax = meta["scales"]["maxs"].AsFloatArray();
                s0Min = meta["sh0"]["mins"].AsFloatArray(); s0Max = meta["sh0"]["maxs"].AsFloatArray();
                if (scMin == null || scMax == null || scMin.Length < 3 || scMax.Length < 3 || s0Min == null || s0Max == null || s0Min.Length < 4 || s0Max.Length < 4)
                    throw new SplatFormatException("SOG: version 1 needs min/max ranges for 'scales' and 'sh0'.");
            }
            else
            {
                scaleBook = Book(meta["scales"]["codebook"], "scales"); colorBook = Book(meta["sh0"]["codebook"], "sh0");
            }

            // higher-order SH: a palette of centroids plus a per-gaussian label
            JsonValue shn = meta["shN"];
            int fileBands = 0, fileCoeffs = 0; Img cen = null, lab = null; float[] shBook = null; float shMin = 0, shMax = 0; int palette = 0;
            if (shn.IsObject && options.MaxShDegree > 0)
            {
                cen = Image(storage, shn["files"][0], 1L << 28); lab = Image(storage, shn["files"][1], maxPixels);
                Same(ml, lab, "shN labels");
                if (version == 1)
                {
                    fileCoeffs = cen.W / 64; shMin = shn["mins"].AsFloat(); shMax = shn["maxs"].AsFloat();
                }
                else
                {
                    fileBands = shn["bands"].AsInt(0);
                    // some writers omit "bands"; the centroid image is 64 entries wide, so its width gives the count
                    fileCoeffs = fileBands == 1 ? 3 : fileBands == 2 ? 8 : fileBands == 3 ? 15 : fileBands == 4 ? 24 : cen.W / 64;
                    shBook = Book(shn["codebook"], "shN");
                }
                if (fileCoeffs != 3 && fileCoeffs != 8 && fileCoeffs != 15 && fileCoeffs != 24) throw new SplatFormatException("SOG: unexpected SH layout (centroid image width " + cen.W + ").");
                if (cen.W < 64 * fileCoeffs) throw new SplatFormatException("SOG: the SH centroid image is too narrow for its band count.");
                palette = cen.H * 64;
            }
            int fileDegree = fileCoeffs >= 15 ? 3 : fileCoeffs >= 8 ? 2 : fileCoeffs >= 3 ? 1 : 0;
            int degree = Math.Min(fileDegree, Math.Max(0, options.MaxShDegree));
            int keep = GaussianFrame.RestCoeffCount(degree);

            var f = new GaussianFrame(n, degree);
            const float InvSqrt2x2 = 1.4142135623730951f; // 2 / sqrt(2)
            float[] rng = new float[3]; for (int k = 0; k < 3; k++) rng[k] = maxs[k] - mins[k];
            SplatParallel.For(n, (from, to) =>
            {
            for (int i = from; i < to; i++)
            {
                int o = i * 4, p = i * 3, q = i * 4;
                for (int k = 0; k < 3; k++)
                {
                    int v16 = mu.Px[o + k] << 8 | ml.Px[o + k];
                    float v = mins[k] + rng[k] * (v16 / 65535f);
                    float a = (float)Math.Exp(Math.Abs(v)) - 1f;
                    f.Positions[p + k] = v < 0 ? -a : a;
                }
                if (version == 3)
                {
                    // splat-transform 3.x: the exponential map p = (2/pi) theta v/|v| sits in the RGB of quats.webp (one byte each,
                    // (b - 128) / 127); the alpha channels of the other images are unused (255). Reading it from those alphas gave
                    // every gaussian the same rotation.
                    float ex = (qt.Px[o] - 128) / 127f, ey = (qt.Px[o + 1] - 128) / 127f, ez = (qt.Px[o + 2] - 128) / 127f;
                    float len = (float)Math.Sqrt(ex * ex + ey * ey + ez * ez);
                    if (len < 1e-6f) { f.Rotations[q + 3] = 1f; }
                    else
                    {
                        double t = len * Math.PI * 0.5; float s = (float)Math.Sin(t) / len;
                        f.Rotations[q] = ex * s; f.Rotations[q + 1] = ey * s; f.Rotations[q + 2] = ez * s; f.Rotations[q + 3] = (float)Math.Cos(t);
                    }
                }
                else
                {
                    float a = (qt.Px[o] / 255f - 0.5f) * InvSqrt2x2, b = (qt.Px[o + 1] / 255f - 0.5f) * InvSqrt2x2, c = (qt.Px[o + 2] / 255f - 0.5f) * InvSqrt2x2;
                    float m = (float)Math.Sqrt(Math.Max(0f, 1f - a * a - b * b - c * c));
                    int mode = qt.Px[o + 3] - 252;
                    float w, x, y, z;
                    switch (mode)
                    {
                        case 0: w = m; x = a; y = b; z = c; break;
                        case 1: w = a; x = m; y = b; z = c; break;
                        case 2: w = a; x = b; y = m; z = c; break;
                        case 3: w = a; x = b; y = c; z = m; break;
                        default: w = 1; x = y = z = 0; break; // invalid tag: identity, and Sanitize keeps it harmless
                    }
                    f.Rotations[q] = x; f.Rotations[q + 1] = y; f.Rotations[q + 2] = z; f.Rotations[q + 3] = w;
                }
                if (version == 1)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        f.Scales[p + k] = (float)Math.Exp(scMin[k] + (scMax[k] - scMin[k]) * (sc.Px[o + k] / 255f));
                        f.ShDc[p + k] = s0Min[k] + (s0Max[k] - s0Min[k]) * (s0.Px[o + k] / 255f);
                    }
                    f.Opacities[i] = Bits.Sigmoid(s0Min[3] + (s0Max[3] - s0Min[3]) * (s0.Px[o + 3] / 255f));
                }
                else
                {
                    for (int k = 0; k < 3; k++)
                    {
                        f.Scales[p + k] = (float)Math.Exp(scaleBook[sc.Px[o + k]]);
                        f.ShDc[p + k] = colorBook[s0.Px[o + k]];
                    }
                    if (version == 3) { float a = s0.Px[o + 3] / 204f; f.Opacities[i] = Math.Min(1f, a * a); }
                    else f.Opacities[i] = s0.Px[o + 3] / 255f;
                }
                if (keep > 0)
                {
                    int label = lab.Px[o] | lab.Px[o + 1] << 8 | (version == 3 ? lab.Px[o + 2] << 16 : 0);
                    if (label >= palette) continue; // out-of-range label: leave the coefficients at zero
                    int cx = (label & 63) * fileCoeffs, cy = label >> 6;
                    long dst = (long)i * keep * 3;
                    for (int k = 0; k < keep; k++)
                    {
                        int co = (cy * cen.W + cx + k) * 4;
                        for (int ch = 0; ch < 3; ch++)
                            f.ShRest[dst + k * 3 + ch] = version == 1 ? shMin + (shMax - shMin) * (cen.Px[co + ch] / 255f) : shBook[cen.Px[co + ch]];
                    }
                }
            }
            });
            int repaired = f.Sanitize();
            string model = meta["model"].AsString("");
            var src = new StaticGaussianSource(f, Name, "version " + version + (model.Length > 0 ? "; " + model : "") + (fileCoeffs == 24 ? "; SH band 4 dropped" : ""));
            src.Info.RepairedCount = repaired;
            src.Info.Antialiased = model == "antialiased";
            return src;
        }

        static float[] Book(JsonValue v, string what)
        {
            float[] b = v.AsFloatArray();
            if (b == null || b.Length == 0) throw new SplatFormatException("SOG: '" + what + "' has no codebook.");
            if (b.Length >= 256) return b;
            var full = new float[256]; Array.Copy(b, full, b.Length);
            for (int i = b.Length; i < 256; i++) full[i] = b[b.Length - 1];
            return full;
        }

        static void Same(Img a, Img b, string what)
        {
            if (a.W != b.W || a.H != b.H) throw new SplatFormatException("SOG: the '" + what + "' image is " + b.W + " x " + b.H + " but the position image is " + a.W + " x " + a.H + ".");
        }

        /// <summary>Reads the named images in order and decodes them on several threads. A null name gives a null image.</summary>
        static Img[] Images(ISplatStorage storage, long maxPixels, params JsonValue[] names)
        {
            var data = new byte[names.Length][]; var result = new Img[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i] == null) continue;
                string file = names[i].AsString();
                if (string.IsNullOrEmpty(file)) throw new SplatFormatException("SOG: meta.json is missing an image file name.");
                data[i] = storage.Read(file);
                if (!WebPLossless.LooksLikeWebP(data[i], data[i].Length)) throw new SplatFormatException("SOG: '" + file + "' is not a WebP image.");
            }
            Action<int> decode = i =>
            {
                if (data[i] == null) return;
                var img = new Img();
                img.Px = WebPLossless.Decode(data[i], out img.W, out img.H, maxPixels);
                result[i] = img;
            };
            if (DepthSorter.MaxThreads <= 1) { for (int i = 0; i < names.Length; i++) decode(i); return result; }
            try { System.Threading.Tasks.Parallel.For(0, names.Length, decode); }
            catch (AggregateException e)
            {
                Exception inner = e.Flatten().InnerException;
                if (inner != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
                throw;
            }
            return result;
        }

        static Img Image(ISplatStorage storage, JsonValue name, long maxPixels)
        {
            string file = name.AsString();
            if (string.IsNullOrEmpty(file)) throw new SplatFormatException("SOG: meta.json is missing an image file name.");
            byte[] data = storage.Read(file);
            if (!WebPLossless.LooksLikeWebP(data, data.Length)) throw new SplatFormatException("SOG: '" + file + "' is not a WebP image.");
            var img = new Img();
            img.Px = WebPLossless.Decode(data, out img.W, out img.H, maxPixels);
            return img;
        }
    }
}
