// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Text;

namespace Moholo.UniversalGaussianSplatting.HostTests
{
    public static class FormatTests
    {
        public static void Run(int fuzzIters)
        {
            Core();
            Ply(fuzzIters);
            Splat(fuzzIters);
            Sequence(fuzzIters);
            Rotation();
            Splatv(fuzzIters);
            Hostile();
        }

        /// <summary>Inputs built to hang, recurse or overflow rather than merely be wrong. Each must be rejected quickly.</summary>
        static void Hostile()
        {
            void Quick(string name, Action body)
            {
                T.Run("hostile input: " + name, () =>
                {
                    var task = System.Threading.Tasks.Task.Run(() => { try { body(); } catch (SplatFormatException) { } });
                    T.True(task.Wait(5000), "returns within 5 seconds");
                    if (task.IsFaulted) throw task.Exception.GetBaseException();
                });
            }
            Quick("sequence manifest that lists itself", () => { using (var s = SplatLoaderRegistry.Open("s.json", Encoding.ASCII.GetBytes("{\"splatSequence\":1,\"fps\":30,\"files\":[\"s.json\"]}"))) s.OpenFrame(0); });
            Quick("PLY element count that wraps the byte offset", () => SplatLoaderRegistry.Open("x.ply", Encoding.ASCII.GetBytes("ply\nformat binary_little_endian 1.0\nelement pad 2305843009213693952\nproperty double v\nelement vertex 1\nproperty float x\nproperty float y\nproperty float z\nend_header\n" + new string('a', 12))).Dispose());
            Quick("ASCII PLY element with a huge count and no properties", () => SplatLoaderRegistry.Open("x.ply", Encoding.ASCII.GetBytes("ply\nformat ascii 1.0\nelement pad 9000000000000000000\nelement vertex 1\nproperty float x\nproperty float y\nproperty float z\nend_header\n1 2 3\n")).Dispose());
            Quick("glTF node that lists itself twice as a child", () => SplatLoaderRegistry.Open("x.gltf", Encoding.ASCII.GetBytes("{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],\"nodes\":[{\"children\":[0,0]}]}")).Dispose());
            T.Run("hostile input: folder with a non-ASCII digit in a frame name", () =>
            {
                string dir = System.IO.Path.Combine("work", "seqtest_digits");
                System.IO.Directory.CreateDirectory(dir);
                byte[] ply = Writers.Ply(Scenes.Random(5, 0, 1), Writers.PlyMode.BinaryLittle);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "f_\u0663.ply"), ply);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "f_1.ply"), ply);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "f_2.ply"), ply);
                using (var s = SplatLoaderRegistry.Open(dir)) T.Eq(s.Info.FrameCount, 2, "only the ASCII-numbered files are frames");
            });
        }

        static void Splatv(int fuzzIters)
        {
            // one gaussian with known motion, written by hand in the documented layout
            byte[] Make(int count)
            {
                string json = "[{\"type\":\"splat\",\"size\":" + (count * 64) + ",\"texwidth\":4096,\"texheight\":1,\"cameras\":[]}]";
                var ms = new System.IO.MemoryStream();
                Writers.U32(ms, 0x674B); Writers.U32(ms, (uint)json.Length);
                byte[] jb = System.Text.Encoding.ASCII.GetBytes(json); ms.Write(jb, 0, jb.Length);
                for (int i = 0; i < count; i++)
                {
                    Writers.F32(ms, 1f + i); Writers.F32(ms, 2f); Writers.F32(ms, 3f);
                    foreach (float h in new[] { 1f, 0f, 0f, 0f, 0.5f, 0.25f, 0.125f, 0f }) Writers.U16(ms, Bits.SingleToHalf(h));       // rotation wxyz, scale xyz, pad
                    ms.WriteByte(255); ms.WriteByte(128); ms.WriteByte(0); ms.WriteByte(204);                                       // colour, opacity 0.8
                    foreach (float h in new[] { 2f, 0f, 0f, 0f, 4f, 0f, 0f, 0f, 8f, 0f }) Writers.U16(ms, Bits.SingleToHalf(h));     // velocity x=2, quadratic y=4, cubic z=8, pad
                    foreach (float h in new[] { 0f, 0f, 0f, 1f }) Writers.U16(ms, Bits.SingleToHalf(h));                             // rotation rate: z grows
                    Writers.U16(ms, Bits.SingleToHalf(0.25f)); Writers.U16(ms, Bits.SingleToHalf(0.5f));                            // time window centre, width
                }
                return ms.ToArray();
            }
            T.Run(".splatv: motion, rotation and time window", () =>
            {
                using (var src = SplatLoaderRegistry.Open("clip.splatv", Make(3)))
                {
                    T.True(src.Info.IsAnimated, "animated"); T.Eq(src.Info.MaxCount, 3, "count");
                    var f = src.OpenFrame(0.25 * Moholo.UniversalGaussianSplatting.Formats.SplatvLoader.DurationSeconds); // dt = 0
                    T.Near(f.Positions[0], 1, 1e-6, "x at centre"); T.Near(f.Opacities[0], 0.8, 1e-6, "opacity at centre");
                    T.Near(f.Scales[1], 0.25, 0, "scale y"); T.Near(0.5 + GaussianFrame.ShC0 * f.ShDc[0], 1.0, 1e-6, "red");
                    f = src.OpenFrame(0.75 * Moholo.UniversalGaussianSplatting.Formats.SplatvLoader.DurationSeconds);         // dt = 0.5
                    T.Near(f.Positions[0], 1 + 2 * 0.5, 1e-5, "x moves linearly"); T.Near(f.Positions[1], 2 + 4 * 0.25, 1e-5, "y quadratic"); T.Near(f.Positions[2], 3 + 8 * 0.125, 1e-5, "z cubic");
                    T.Near(f.Opacities[0], 0.8 * Math.Exp(-1.0), 1e-5, "opacity fades by the time window");
                    T.Near(f.Rotations[2] / f.Rotations[3], 0.5, 1e-5, "rotation moves linearly then is normalised");
                    T.Near(f.Positions[3], 2 + 1.0, 1e-5, "second gaussian");
                    Fuzz.Check(f);
                }
            });
            T.Run(".splatv rejects a partial record even when the declared chunk fits", () =>
            {
                var data = Make(1);
                string header = System.Text.Encoding.ASCII.GetString(data, 8, data.Length - 72);
                int pos = header.IndexOf("64", StringComparison.Ordinal);
                T.True(pos >= 0, "chunk size in header");
                data[8 + pos + 1] = (byte)'5';
                Array.Resize(ref data, data.Length + 1);
                T.Throws(() => SplatLoaderRegistry.Open("clip.splatv", data), "partial record");
            });
            T.Run(".splatv fuzz (" + fuzzIters + ")", () => Fuzz.Run("f.splatv", Make(40), fuzzIters, 81));
        }

        static double EvalRest(GaussianFrame f, int i, int ch, double x, double y, double z)
        {
            double v = 0; var basis = new double[7]; int first = 0, rest = GaussianFrame.RestCoeffCount(f.ShDegree);
            for (int band = 1; band <= f.ShDegree; band++)
            {
                Frames.ShBand(band, x, y, z, basis);
                for (int k = 0; k < 2 * band + 1; k++) v += basis[k] * f.ShRest[((long)i * rest + first + k) * 3 + ch];
                first += 2 * band + 1;
            }
            return v;
        }

        static double[] Cov(GaussianFrame f, int i)
        {
            double x = f.Rotations[i * 4], y = f.Rotations[i * 4 + 1], z = f.Rotations[i * 4 + 2], w = f.Rotations[i * 4 + 3];
            double[,] R =
            {
                { 1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y) },
                { 2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x) },
                { 2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y) },
            };
            var o = new double[6]; int t = 0;
            foreach (var (a, b) in new[] { (0, 0), (1, 1), (2, 2), (0, 1), (0, 2), (1, 2) })
            {
                double c = 0;
                for (int k = 0; k < 3; k++) { double s = f.Scales[i * 3 + k]; c += R[a, k] * R[b, k] * s * s; }
                o[t++] = c;
            }
            return o;
        }

        static void Rotation()
        {
            T.Run("frame rotation: view-dependent colour turns with the rotation; matches the Y/Z flip; inverse restores", () =>
            {
                var r = new Scenes.Rng(91);
                for (int trial = 0; trial < 6; trial++)
                {
                    // random rotation from a random unit quaternion
                    double qx = r.Range(-1, 1), qy = r.Range(-1, 1), qz = r.Range(-1, 1), qw = r.Range(-1, 1), qn = Math.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
                    qx /= qn; qy /= qn; qz /= qn; qw /= qn;
                    double[] R =
                    {
                        1 - 2 * (qy * qy + qz * qz), 2 * (qx * qy - qw * qz), 2 * (qx * qz + qw * qy),
                        2 * (qx * qy + qw * qz), 1 - 2 * (qx * qx + qz * qz), 2 * (qy * qz - qw * qx),
                        2 * (qx * qz - qw * qy), 2 * (qy * qz + qw * qx), 1 - 2 * (qx * qx + qy * qy),
                    };
                    double[] Rt = { R[0], R[3], R[6], R[1], R[4], R[7], R[2], R[5], R[8] };
                    var a = Scenes.Random(40, 3, 200 + (ulong)trial); var b = Scenes.Random(40, 3, 200 + (ulong)trial);
                    Frames.Rotate(b, R);
                    for (int i = 0; i < a.Count; i++)
                    {
                        // a direction d seen on the rotated frame is direction R^T d on the original
                        double dx = r.Range(-1, 1), dy = r.Range(-1, 1), dz = r.Range(-1, 1), dn = Math.Sqrt(dx * dx + dy * dy + dz * dz); dx /= dn; dy /= dn; dz /= dn;
                        double sx = Rt[0] * dx + Rt[1] * dy + Rt[2] * dz, sy = Rt[3] * dx + Rt[4] * dy + Rt[5] * dz, sz = Rt[6] * dx + Rt[7] * dy + Rt[8] * dz;
                        for (int ch = 0; ch < 3; ch++) T.Near(EvalRest(b, i, ch, dx, dy, dz), EvalRest(a, i, ch, sx, sy, sz), 2e-5, "colour of gaussian " + i);
                        for (int k = 0; k < 3; k++) T.Near(b.Positions[i * 3 + k], R[k * 3] * a.Positions[i * 3] + R[k * 3 + 1] * a.Positions[i * 3 + 1] + R[k * 3 + 2] * a.Positions[i * 3 + 2], 1e-5, "position");
                    }
                    Frames.Rotate(b, Rt);
                    string diff = Scenes.Compare(a, b, 2e-5f, 1e-6f, 1e-6f, 0, 0, 3e-5f);
                    T.True(diff == null, "rotate then inverse restores the frame, got " + diff);
                }
                var c = Scenes.Random(30, 3, 300); var d = Scenes.Random(30, 3, 300);
                Frames.FlipYZ(c); Frames.Rotate(d, new double[] { 1, 0, 0, 0, -1, 0, 0, 0, -1 });
                // the two paths may pick different (equivalent) quaternions for the same ellipsoid: compare the ellipsoids
                for (int i = 0; i < c.Count; i++)
                {
                    double[] ca = Cov(c, i), cb = Cov(d, i);
                    for (int k = 0; k < 6; k++) T.Near(ca[k], cb[k], 1e-7 + 1e-5 * Math.Abs(ca[k]), "covariance of gaussian " + i);
                    for (int k = 0; k < 3; k++) T.Near(c.Positions[i * 3 + k], d.Positions[i * 3 + k], 1e-6, "position");
                }
                for (long k = 0; k < c.ShRest.LongLength; k++) T.Near(c.ShRest[k], d.ShRest[k], 1e-5, "sh");
            });
        }

        static void Sequence(int fuzzIters)
        {
            string dir = System.IO.Path.Combine("work", "seqtest");
            T.Run("sequence: folder of numbered PLY files", () =>
            {
                System.IO.Directory.CreateDirectory(dir);
                var frames = new GaussianFrame[5];
                // written out of order and with a non-frame file next to them
                foreach (int i in new[] { 3, 0, 4, 1, 2 })
                {
                    frames[i] = Scenes.Random(200 + i * 10, 1, 50 + (ulong)i);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "take_" + (i + 8).ToString("000") + ".ply"), Writers.Ply(frames[i], Writers.PlyMode.BinaryLittle));
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "readme.txt"), "not a frame");
                using (var src = SplatLoaderRegistry.Open(dir, new SplatLoadOptions { SequenceFrameRate = 10 }))
                {
                    T.Eq(src.Info.FrameCount, 5, "frame count"); T.Near(src.Info.FrameRate, 10, 0, "fps"); T.True(src.Info.IsAnimated, "animated");
                    foreach (int i in new[] { 0, 4, 2, 2, 3, 1, 0 })
                    {
                        var g = src.OpenFrame((i + 0.5) / 10.0);
                        string diff = Scenes.Compare(frames[i], g, 1e-6f, 2e-6f, 1e-6f, 1e-6f, 1e-6f, 1e-6f);
                        T.True(diff == null, "frame " + i + " equal, got " + diff);
                    }
                    T.Eq(src.OpenFrame(99).Count, frames[4].Count, "time past the end clamps to the last frame");
                    T.Eq(src.Info.MaxCount, frames[4].Count, "max count grows with the frames seen");
                }
            });
            T.Run("sequence: JSON manifest with files and with pattern; clear errors", () =>
            {
                string m1 = "{\"splatSequence\":1,\"fps\":24,\"files\":[\"take_010.ply\",\"take_008.ply\"]}";
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "pick.json"), m1);
                using (var src = SplatLoaderRegistry.Open(System.IO.Path.Combine(dir, "pick.json")))
                {
                    T.Eq(src.Info.FrameCount, 2, "frames"); T.Eq(src.OpenFrame(0).Count, 220, "first listed file"); T.Eq(src.OpenFrame(1.0 / 24 + 0.001).Count, 200, "second listed file");
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "pat.json"), "{\"splatSequence\":1,\"fps\":30,\"pattern\":\"take_{0:000}.ply\",\"start\":8,\"count\":5}");
                using (var src = SplatLoaderRegistry.Open(System.IO.Path.Combine(dir, "pat.json"))) T.Eq(src.Info.FrameCount, 5, "pattern frames");
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "bad.json"), "{\"splatSequence\":1,\"fps\":30,\"pattern\":\"take_{0:000}.ply\",\"start\":8,\"count\":9}");
                using (var src = SplatLoaderRegistry.Open(System.IO.Path.Combine(dir, "bad.json")))
                {
                    try { src.OpenFrame(8.5 / 30); throw new Exception("no error"); }
                    catch (SplatFormatException e) { T.True(e.Message.Contains("missing") && e.Message.Contains("take_016.ply"), "names the missing frame: " + e.Message); }
                }
                T.Throws(() => SplatLoaderRegistry.Open("s.json", System.Text.Encoding.ASCII.GetBytes("{\"splatSequence\":1,\"fps\":-3,\"files\":[\"a.ply\"]}")), "bad fps");
                T.Throws(() => SplatLoaderRegistry.Open("s.json", System.Text.Encoding.ASCII.GetBytes("{\"splatSequence\":1}")), "no files");
            });
            T.Run("sequence: manifest fuzz (" + fuzzIters + ")", () =>
            {
                byte[] good = System.IO.File.ReadAllBytes(System.IO.Path.Combine(dir, "pick.json"));
                var sib = new System.Collections.Generic.Dictionary<string, byte[]>();
                foreach (string n in new[] { "take_010.ply", "take_008.ply" }) sib[n] = System.IO.File.ReadAllBytes(System.IO.Path.Combine(dir, n));
                Fuzz.Run("pick.json", good, fuzzIters, 71, sib);
            });
        }

        static void Core()
        {
            T.Run("half float round trip", () =>
            {
                var r = new Scenes.Rng(3);
                for (int i = 0; i < 200000; i++)
                {
                    ushort h = (ushort)r.Next();
                    float f = Bits.HalfToSingle(h);
                    if (float.IsNaN(f)) continue;
                    T.Eq(Bits.SingleToHalf(f), h, "half bits");
                }
                T.Near(Bits.HalfToSingle(Bits.SingleToHalf(0.1f)), 0.1, 1e-4, "0.1");
                T.Eq(Bits.SingleToHalf(1e9f), 0x7bff, "saturate");
            });
            T.Run("registry rejects unknown data", () =>
            {
                T.Throws(() => SplatLoaderRegistry.Open("thing.bin", new byte[] { 1, 2, 3, 4, 5 }), "unknown bytes");
                T.Throws(() => SplatLoaderRegistry.Open("empty.ply", new byte[0]), "empty file");
                T.Throws(() => SplatLoaderRegistry.Open("/nonexistent/dir/file.ply"), "missing file");
            });
            T.Run("sanitize repairs bad rows", () =>
            {
                var f = Scenes.Random(10, 1, 5);
                f.Positions[0] = float.NaN; f.Scales[4] = float.PositiveInfinity; f.Rotations[8] = f.Rotations[9] = f.Rotations[10] = f.Rotations[11] = 0;
                f.Opacities[3] = 7f; f.ShRest[5] = float.NaN;
                int n = f.Sanitize();
                T.Eq(n, 3, "repaired rows");
                Fuzz.Check(f);
            });
        }

        static void Ply(int fuzzIters)
        {
            foreach (int deg in new[] { 0, 1, 2, 3 })
            {
                int d = deg;
                T.Run("ply binary little-endian sh" + d, () => RoundTripPly(d, Writers.PlyMode.BinaryLittle, 1e-6f));
            }
            T.Run("ply binary big-endian sh3", () => RoundTripPly(3, Writers.PlyMode.BinaryBig, 1e-6f));
            foreach (int deg in new[] { 0, 1, 2, 3 })
            {
                int d = deg;
                // the package's own writer (masked copies of a scene): what the loader reads back is what was written
                T.Run("ply writer of the package sh" + d, () =>
                {
                    var f = Scenes.Random(5000, d, 91 + (ulong)d);
                    var ms = new System.IO.MemoryStream(); Moholo.UniversalGaussianSplatting.Formats.PlyWriter.Write(ms, f);
                    using (var src = SplatLoaderRegistry.Open("scene.ply", ms.ToArray()))
                    {
                        var g = src.OpenFrame(0);
                        string diff = Scenes.Compare(f, g, 1e-6f, 4e-6f, 1e-6f, 2e-6f, 1e-6f, 1e-6f);
                        T.True(diff == null, "frames equal, got " + diff);
                    }
                });
            }
            T.Run("ply ascii sh2", () => RoundTripPly(2, Writers.PlyMode.Ascii, 1e-6f));
            T.Run("ply max sh degree option", () =>
            {
                var f = Scenes.Random(500, 3, 9);
                using (var src = SplatLoaderRegistry.Open("a.ply", Writers.Ply(f, Writers.PlyMode.BinaryLittle), new SplatLoadOptions { MaxShDegree = 1 }))
                {
                    var g = src.OpenFrame(0);
                    T.Eq(g.ShDegree, 1, "degree");
                    f.TruncateSh(1);
                    T.True(Scenes.Compare(f, g, 1e-6f, 1e-5f, 1e-6f, 1e-6f, 1e-6f, 1e-6f) == null, "truncated frame equal");
                }
            });
            T.Run("ply point cloud with byte colours", () =>
            {
                string head = "ply\nformat ascii 1.0\nelement vertex 2\nproperty float x\nproperty float y\nproperty float z\n" +
                              "property uchar red\nproperty uchar green\nproperty uchar blue\nend_header\n0 0 0 255 0 0\n1 2 3 0 255 0\n";
                using (var src = SplatLoaderRegistry.Open("pc.ply", Encoding.ASCII.GetBytes(head)))
                {
                    var g = src.OpenFrame(0);
                    T.Eq(g.Count, 2, "count");
                    T.Near(0.5 + GaussianFrame.ShC0 * g.ShDc[0], 1.0, 1e-5, "red");
                    T.Near(g.Positions[5], 3, 0, "z");
                    T.Near(g.Opacities[1], 1, 0, "opacity");
                }
            });
            T.Run("ply with a leading list element and CRLF header", () =>
            {
                var f = Scenes.Random(50, 0, 4);
                byte[] plain = Writers.Ply(f, Writers.PlyMode.BinaryLittle);
                string hs = Encoding.ASCII.GetString(plain, 0, IndexOf(plain, "end_header\n") + 11);
                string hs2 = hs.Replace("element vertex", "element face 2\nproperty list uchar int vertex_indices\nelement vertex").Replace("\n", "\r\n");
                var ms = new System.IO.MemoryStream();
                byte[] hb = Encoding.ASCII.GetBytes(hs2); ms.Write(hb, 0, hb.Length);
                ms.WriteByte(3); for (int k = 0; k < 12; k++) ms.WriteByte(0);
                ms.WriteByte(1); for (int k = 0; k < 4; k++) ms.WriteByte(0);
                ms.Write(plain, hs.Length, plain.Length - hs.Length);
                using (var src = SplatLoaderRegistry.Open("l.ply", ms.ToArray()))
                    T.True(Scenes.Compare(f, src.OpenFrame(0), 1e-6f, 1e-5f, 1e-6f, 1e-6f, 1e-6f, 1e-6f) == null, "frame equal");
            });
            T.Run("ply errors are clear", () =>
            {
                var f = Scenes.Random(100, 0, 4);
                byte[] good = Writers.Ply(f, Writers.PlyMode.BinaryLittle);
                byte[] cut = new byte[good.Length - 100]; Array.Copy(good, cut, cut.Length);
                try { SplatLoaderRegistry.Open("cut.ply", cut); throw new Exception("no error"); }
                catch (SplatFormatException e) { T.True(e.Message.Contains("truncated"), "message mentions truncation: " + e.Message); }
                T.Throws(() => SplatLoaderRegistry.Open("x.ply", Encoding.ASCII.GetBytes("ply\nformat ascii 1.0\nelement vertex 99999999999\nproperty float x\nend_header\n")), "huge count");
                T.Throws(() => SplatLoaderRegistry.Open("x.ply", Encoding.ASCII.GetBytes("ply\nformat ascii 1.0\nelement face 1\nproperty float x\nend_header\n1\n")), "no vertex element");
            });
            T.Run("ply fuzz (" + fuzzIters + " x 3)", () =>
            {
                var f = Scenes.Random(300, 2, 21);
                Fuzz.Run("f.ply", Writers.Ply(f, Writers.PlyMode.BinaryLittle), fuzzIters, 1);
                Fuzz.Run("f.ply", Writers.Ply(f, Writers.PlyMode.BinaryBig), fuzzIters, 2);
                Fuzz.Run("f.ply", Writers.Ply(Scenes.Random(40, 1, 22), Writers.PlyMode.Ascii), fuzzIters, 3);
            });
        }

        static int IndexOf(byte[] d, string s)
        {
            byte[] p = Encoding.ASCII.GetBytes(s);
            for (int i = 0; i + p.Length <= d.Length; i++)
            {
                int k = 0; while (k < p.Length && d[i + k] == p[k]) k++;
                if (k == p.Length) return i;
            }
            return -1;
        }

        static void RoundTripPly(int degree, Writers.PlyMode mode, float tol)
        {
            var f = Scenes.Random(2000, degree, 7 + (ulong)degree);
            using (var src = SplatLoaderRegistry.Open("scene.ply", Writers.Ply(f, mode)))
            {
                T.True(src.Info.Format == "3DGS PLY", "format name");
                var g = src.OpenFrame(0);
                string diff = Scenes.Compare(f, g, tol, 2e-6f, 1e-6f, 1e-6f, tol, tol);
                T.True(diff == null, "frames equal, got " + diff);
                T.Eq(src.Info.RepairedCount, 0, "repaired");
            }
        }

        static void Splat(int fuzzIters)
        {
            T.Run(".splat round trip", () =>
            {
                var f = Scenes.Random(3000, 0, 31);
                using (var src = SplatLoaderRegistry.Open("scene.splat", Writers.Splat(f)))
                {
                    var g = src.OpenFrame(0);
                    string diff = Scenes.Compare(f, g, 0f, 0f, 2e-3f, 0.5f / 255f + 1e-6f, 0.5f / 255f / GaussianFrame.ShC0 + 1e-5f, 0f);
                    T.True(diff == null, "frames equal, got " + diff);
                }
            });
            T.Run(".splat fuzz (" + fuzzIters + ")", () => Fuzz.Run("f.splat", Writers.Splat(Scenes.Random(200, 0, 33)), fuzzIters, 4));
        }
    }
}
