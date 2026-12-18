// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using Moholo.UniversalGaussianSplatting.Codecs;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// glTF 2.0 / GLB carrying gaussians in the KHR_gaussian_splatting extension (POINTS primitives
    /// with per-gaussian rotation, scale, opacity and SH accessors). Scale and opacity are linear,
    /// rotation is a unit (x, y, z, w) quaternion, SH is one VEC3 accessor per coefficient.
    /// Node transforms are applied to position, rotation and scale. An SPZ payload nested in the
    /// extension (draft compression extension) is decoded when present.
    /// The glTF frame is Y-up / Z-back; converted here to the common frame.
    /// </summary>
    public sealed class GltfLoader : ISplatLoader
    {
        const string Ext = "KHR_gaussian_splatting";
        public string Name { get { return "glTF KHR_gaussian_splatting"; } }
        public string[] Extensions { get { return new[] { ".glb", ".gltf" }; } }

        public int Probe(byte[] head, int headLength, string fileName)
        {
            string text = System.Text.Encoding.ASCII.GetString(head, 0, headLength);
            bool glb = headLength >= 12 && head[0] == 'g' && head[1] == 'l' && head[2] == 'T' && head[3] == 'F';
            string lower = fileName.ToLowerInvariant();
            if (glb) return text.Contains(Ext) || lower.EndsWith(".glb") ? 70 : 0;
            if (lower.EndsWith(".gltf") && text.Contains("\"asset\"")) return 70;
            return 0;
        }

        sealed class Ctx
        {
            public JsonValue Root; public ISplatStorage Storage; public byte[] Bin; public Dictionary<int, byte[]> Buffers = new Dictionary<int, byte[]>();
            public SplatLoadOptions Options; public List<GaussianFrame> Parts = new List<GaussianFrame>(); public string Notes = "";
            public long Total; public int Visits;
        }

        public IGaussianSource Load(ISplatStorage storage, SplatLoadOptions options)
        {
            byte[] d = storage.ReadMain();
            var c = new Ctx { Storage = storage, Options = options };
            if (d.Length >= 12 && d[0] == 'g' && d[1] == 'l' && d[2] == 'T' && d[3] == 'F')
            {
                var r = new ByteReader(d);
                r.Skip(4);
                if (r.U32() != 2) throw new SplatFormatException("glTF: only GLB version 2 is supported.");
                r.Skip(4);
                int jsonLen = r.I32(); if (r.U32() != 0x4E4F534Au) throw new SplatFormatException("glTF: the first GLB chunk is not JSON.");
                r.Need(jsonLen);
                c.Root = Json.Parse(d, r.Pos, jsonLen, "glTF");
                r.Skip(jsonLen);
                if (r.Remaining >= 8)
                {
                    int binLen = r.I32(); uint type = r.U32();
                    if (type == 0x004E4942u) { r.Need(binLen); c.Bin = new byte[binLen]; Buffer.BlockCopy(d, r.Pos, c.Bin, 0, binLen); }
                }
            }
            else c.Root = Json.Parse(d, 0, d.Length, "glTF");
            if (!c.Root.IsObject) throw new SplatFormatException("glTF: the document is not a JSON object.");

            // walk the default scene so node transforms are honoured; fall back to every mesh
            JsonValue scenes = c.Root["scenes"], nodes = c.Root["nodes"];
            int sceneIndex = c.Root["scene"].AsInt(0);
            bool walked = false;
            if (scenes.IsArray && scenes[sceneIndex].IsObject && nodes.IsArray)
            {
                JsonValue roots = scenes[sceneIndex]["nodes"];
                for (int i = 0; i < roots.Count; i++) { Node(c, roots[i].AsInt(-1), Identity(), 0); walked = true; }
            }
            if (!walked || c.Parts.Count == 0)
            {
                JsonValue meshes = c.Root["meshes"];
                for (int m = 0; m < meshes.Count; m++) Mesh(c, meshes[m], Identity());
            }
            if (c.Parts.Count == 0)
                throw new SplatFormatException("glTF: the file has no " + Ext + " primitives. It is a regular glTF model, not a gaussian splat.");
            GaussianFrame f = Merge(c.Parts);
            Frames.FlipYZ(f);
            int repaired = f.Sanitize();
            var src = new StaticGaussianSource(f, Name, c.Notes.Trim(' ', ';'));
            src.Info.RepairedCount = repaired;
            return src;
        }

        static double[] Identity() { return new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 }; } // column-major

        static double[] Mul(double[] a, double[] b)
        {
            var r = new double[16];
            for (int col = 0; col < 4; col++)
                for (int row = 0; row < 4; row++)
                {
                    double s = 0;
                    for (int k = 0; k < 4; k++) s += a[k * 4 + row] * b[col * 4 + k];
                    r[col * 4 + row] = s;
                }
            return r;
        }

        static double[] Local(JsonValue node)
        {
            float[] m = node["matrix"].AsFloatArray();
            if (m != null && m.Length == 16) { var r = new double[16]; for (int i = 0; i < 16; i++) r[i] = m[i]; return r; }
            float[] t = node["translation"].AsFloatArray(), q = node["rotation"].AsFloatArray(), s = node["scale"].AsFloatArray();
            double tx = 0, ty = 0, tz = 0, qx = 0, qy = 0, qz = 0, qw = 1, sx = 1, sy = 1, sz = 1;
            if (t != null && t.Length == 3) { tx = t[0]; ty = t[1]; tz = t[2]; }
            if (q != null && q.Length == 4) { qx = q[0]; qy = q[1]; qz = q[2]; qw = q[3]; }
            if (s != null && s.Length == 3) { sx = s[0]; sy = s[1]; sz = s[2]; }
            return new double[]
            {
                (1 - 2 * (qy * qy + qz * qz)) * sx, (2 * (qx * qy + qw * qz)) * sx, (2 * (qx * qz - qw * qy)) * sx, 0,
                (2 * (qx * qy - qw * qz)) * sy, (1 - 2 * (qx * qx + qz * qz)) * sy, (2 * (qy * qz + qw * qx)) * sy, 0,
                (2 * (qx * qz + qw * qy)) * sz, (2 * (qy * qz - qw * qx)) * sz, (1 - 2 * (qx * qx + qy * qy)) * sz, 0,
                tx, ty, tz, 1,
            };
        }

        void Node(Ctx c, int index, double[] parent, int depth)
        {
            JsonValue node = c.Root["nodes"][index];
            if (!node.IsObject || depth > 64) return;
            // node graphs are trees in valid files; a graph that shares or loops children would be walked without end
            if (++c.Visits > 1000000) throw new SplatFormatException("glTF: the node hierarchy loops or is implausibly large.");
            double[] world = Mul(parent, Local(node));
            int mesh = node["mesh"].AsInt(-1);
            if (mesh >= 0) Mesh(c, c.Root["meshes"][mesh], world);
            JsonValue kids = node["children"];
            for (int i = 0; i < kids.Count && i < 100000; i++)
            {
                // references are counted whether or not they resolve: a file can also be slow through dangling ones
                if (++c.Visits > 1000000) throw new SplatFormatException("glTF: the node hierarchy loops or is implausibly large.");
                Node(c, kids[i].AsInt(-1), world, depth + 1);
            }
        }

        void Mesh(Ctx c, JsonValue mesh, double[] world)
        {
            JsonValue prims = mesh["primitives"];
            for (int i = 0; i < prims.Count; i++)
            {
                JsonValue ext = prims[i]["extensions"][Ext];
                if (!ext.IsObject) continue;
                GaussianFrame f = Primitive(c, prims[i], ext);
                c.Total += f.Count;
                SplatLoaderRegistry.CheckCount("glTF", c.Total, 0, 0, c.Options);
                Apply(f, world, c);
                c.Parts.Add(f);
            }
        }

        GaussianFrame Primitive(Ctx c, JsonValue prim, JsonValue ext)
        {
            string kernel = ext["kernel"].AsString("ellipse");
            if (kernel != "ellipse") c.Notes += "; kernel '" + kernel + "' drawn as ellipse";
            string cs = ext["colorSpace"].AsString("srgb_rec709_display");
            if (cs != "srgb_rec709_display") c.Notes += "; colour space '" + cs + "' shown as sRGB";

            JsonValue spz = ext["extensions"]["KHR_gaussian_splatting_compression_spz_2"];
            if (spz.IsObject)
            {
                byte[] blob; int off, len;
                View(c, spz["bufferView"].AsInt(-1), out blob, out off, out len, out int stride);
                c.Notes += "; SPZ-compressed primitive";
                return SpzLoader.Decode(blob, off, len, c.Options, out string n2, false);
            }

            JsonValue attrs = prim["attributes"];
            int aPos = attrs["POSITION"].AsInt(-1), aRot = attrs[Ext + ":ROTATION"].AsInt(-1), aScale = attrs[Ext + ":SCALE"].AsInt(-1),
                aOp = attrs[Ext + ":OPACITY"].AsInt(-1), aDc = attrs[Ext + ":SH_DEGREE_0_COEF_0"].AsInt(-1);
            if (aPos < 0 || aRot < 0 || aScale < 0 || aOp < 0) throw new SplatFormatException("glTF: a " + Ext + " primitive lacks POSITION, ROTATION, SCALE or OPACITY.");
            int fileDegree = 0;
            for (int l = 1; l <= 3; l++) { if (attrs[Ext + ":SH_DEGREE_" + l + "_COEF_0"].AsInt(-1) >= 0) fileDegree = l; else break; }
            int degree = Math.Min(fileDegree, Math.Max(0, c.Options.MaxShDegree));

            float[] pos = Accessor(c, aPos, 3, false);
            int n = pos.Length / 3;
            float[] rot = Accessor(c, aRot, 4, true), scale = Accessor(c, aScale, 3, false), op = Accessor(c, aOp, 1, true);
            if (rot.Length / 4 != n || scale.Length / 3 != n || op.Length != n) throw new SplatFormatException("glTF: the gaussian accessors have different counts.");
            var f = new GaussianFrame(n, degree);
            Array.Copy(pos, f.Positions, n * 3); Array.Copy(rot, f.Rotations, n * 4); Array.Copy(scale, f.Scales, n * 3); Array.Copy(op, f.Opacities, n);
            if (aDc >= 0)
            {
                float[] dc = Accessor(c, aDc, 3, false);
                if (dc.Length / 3 != n) throw new SplatFormatException("glTF: the SH accessors have different counts.");
                Array.Copy(dc, f.ShDc, n * 3);
            }
            else
            {
                int aCol = attrs["COLOR_0"].AsInt(-1);
                if (aCol >= 0)
                {
                    int comps = c.Root["accessors"][aCol]["type"].AsString("") == "VEC4" ? 4 : 3;
                    float[] col = Accessor(c, aCol, comps, true);
                    for (int i = 0; i < n && i * comps + 2 < col.Length; i++)
                        for (int k = 0; k < 3; k++) f.ShDc[i * 3 + k] = (LinearToSrgb(col[i * comps + k]) - 0.5f) / GaussianFrame.ShC0;
                    c.Notes += "; colour from COLOR_0";
                }
            }
            int kc = 0;
            for (int l = 1; l <= degree; l++)
                for (int m = 0; m < 2 * l + 1; m++, kc++)
                {
                    int a = attrs[Ext + ":SH_DEGREE_" + l + "_COEF_" + m].AsInt(-1);
                    if (a < 0) throw new SplatFormatException("glTF: SH degree " + l + " is incomplete (coefficient " + m + " missing).");
                    float[] co = Accessor(c, a, 3, false);
                    if (co.Length / 3 != n) throw new SplatFormatException("glTF: the SH accessors have different counts.");
                    int rest = GaussianFrame.RestCoeffCount(degree);
                    for (int i = 0; i < n; i++)
                    {
                        long dst = ((long)i * rest + kc) * 3;
                        f.ShRest[dst] = co[i * 3]; f.ShRest[dst + 1] = co[i * 3 + 1]; f.ShRest[dst + 2] = co[i * 3 + 2];
                    }
                }
            return f;
        }

        static float LinearToSrgb(float v)
        {
            if (v <= 0f) return 0f; if (v >= 1f) return 1f;
            return v <= 0.0031308f ? v * 12.92f : 1.055f * (float)Math.Pow(v, 1.0 / 2.4) - 0.055f;
        }

        void Apply(GaussianFrame f, double[] m, Ctx c)
        {
            bool identity = true; double[] id = Identity();
            for (int i = 0; i < 16; i++) if (Math.Abs(m[i] - id[i]) > 1e-9) identity = false;
            if (identity) return;
            double sx = Math.Sqrt(m[0] * m[0] + m[1] * m[1] + m[2] * m[2]), sy = Math.Sqrt(m[4] * m[4] + m[5] * m[5] + m[6] * m[6]), sz = Math.Sqrt(m[8] * m[8] + m[9] * m[9] + m[10] * m[10]);
            if (sx < 1e-12 || sy < 1e-12 || sz < 1e-12) throw new SplatFormatException("glTF: a node transform has zero scale.");
            double s = Math.Pow(sx * sy * sz, 1.0 / 3.0);
            if (Math.Abs(sx - sy) > 1e-4 * s || Math.Abs(sx - sz) > 1e-4 * s) c.Notes += "; non-uniform node scale approximated";
            // rotation part as a quaternion
            double r00 = m[0] / sx, r10 = m[1] / sx, r20 = m[2] / sx, r01 = m[4] / sy, r11 = m[5] / sy, r21 = m[6] / sy, r02 = m[8] / sz, r12 = m[9] / sz, r22 = m[10] / sz;
            double qw, qx, qy, qz, tr = r00 + r11 + r22;
            if (tr > 0) { double k = Math.Sqrt(tr + 1) * 2; qw = k / 4; qx = (r21 - r12) / k; qy = (r02 - r20) / k; qz = (r10 - r01) / k; }
            else if (r00 > r11 && r00 > r22) { double k = Math.Sqrt(1 + r00 - r11 - r22) * 2; qw = (r21 - r12) / k; qx = k / 4; qy = (r01 + r10) / k; qz = (r02 + r20) / k; }
            else if (r11 > r22) { double k = Math.Sqrt(1 + r11 - r00 - r22) * 2; qw = (r02 - r20) / k; qx = (r01 + r10) / k; qy = k / 4; qz = (r12 + r21) / k; }
            else { double k = Math.Sqrt(1 + r22 - r00 - r11) * 2; qw = (r10 - r01) / k; qx = (r02 + r20) / k; qy = (r12 + r21) / k; qz = k / 4; }
            bool rotated = Math.Abs(Math.Abs(qw) - 1) > 1e-6;
            if (rotated && f.ShDegree > 0) c.Notes += "; view-dependent colour not rotated with the node";
            for (int i = 0; i < f.Count; i++)
            {
                int p = i * 3, q = i * 4;
                double x = f.Positions[p], y = f.Positions[p + 1], z = f.Positions[p + 2];
                f.Positions[p] = (float)(m[0] * x + m[4] * y + m[8] * z + m[12]);
                f.Positions[p + 1] = (float)(m[1] * x + m[5] * y + m[9] * z + m[13]);
                f.Positions[p + 2] = (float)(m[2] * x + m[6] * y + m[10] * z + m[14]);
                f.Scales[p] = (float)(f.Scales[p] * s); f.Scales[p + 1] = (float)(f.Scales[p + 1] * s); f.Scales[p + 2] = (float)(f.Scales[p + 2] * s);
                double ax = f.Rotations[q], ay = f.Rotations[q + 1], az = f.Rotations[q + 2], aw = f.Rotations[q + 3];
                f.Rotations[q] = (float)(qw * ax + qx * aw + qy * az - qz * ay);
                f.Rotations[q + 1] = (float)(qw * ay - qx * az + qy * aw + qz * ax);
                f.Rotations[q + 2] = (float)(qw * az + qx * ay - qy * ax + qz * aw);
                f.Rotations[q + 3] = (float)(qw * aw - qx * ax - qy * ay - qz * az);
            }
        }

        static GaussianFrame Merge(List<GaussianFrame> parts)
        {
            if (parts.Count == 1) return parts[0];
            long total = 0; int degree = 0;
            foreach (var p in parts) { total += p.Count; degree = Math.Max(degree, p.ShDegree); }
            var f = new GaussianFrame((int)total, degree);
            int rest = GaussianFrame.RestCoeffCount(degree), at = 0;
            foreach (var p in parts)
            {
                Array.Copy(p.Positions, 0, f.Positions, at * 3, p.Count * 3); Array.Copy(p.Scales, 0, f.Scales, at * 3, p.Count * 3);
                Array.Copy(p.Rotations, 0, f.Rotations, at * 4, p.Count * 4); Array.Copy(p.Opacities, 0, f.Opacities, at, p.Count);
                Array.Copy(p.ShDc, 0, f.ShDc, at * 3, p.Count * 3);
                int pr = GaussianFrame.RestCoeffCount(p.ShDegree);
                for (int i = 0; i < p.Count && pr > 0; i++) Array.Copy(p.ShRest, (long)i * pr * 3, f.ShRest, ((long)at + i) * rest * 3, pr * 3);
                at += p.Count;
            }
            return f;
        }

        byte[] BufferData(Ctx c, int index)
        {
            byte[] b;
            if (c.Buffers.TryGetValue(index, out b)) return b;
            JsonValue buf = c.Root["buffers"][index];
            if (!buf.IsObject) throw new SplatFormatException("glTF: buffer " + index + " does not exist.");
            string uri = buf["uri"].AsString();
            if (uri == null)
            {
                if (index != 0 || c.Bin == null) throw new SplatFormatException("glTF: buffer " + index + " has no data.");
                b = c.Bin;
            }
            else if (uri.StartsWith("data:", StringComparison.Ordinal))
            {
                int comma = uri.IndexOf(',');
                if (comma < 0 || uri.IndexOf(";base64", StringComparison.Ordinal) < 0) throw new SplatFormatException("glTF: unsupported data URI.");
                try { b = Convert.FromBase64String(uri.Substring(comma + 1)); }
                catch (FormatException) { throw new SplatFormatException("glTF: invalid base64 buffer."); }
            }
            else b = c.Storage.Read(Uri.UnescapeDataString(uri));
            c.Buffers[index] = b;
            return b;
        }

        void View(Ctx c, int index, out byte[] data, out int offset, out int length, out int stride)
        {
            JsonValue v = c.Root["bufferViews"][index];
            if (!v.IsObject) throw new SplatFormatException("glTF: buffer view " + index + " does not exist.");
            data = BufferData(c, v["buffer"].AsInt(-1));
            long off = v["byteOffset"].AsLong(0), len = v["byteLength"].AsLong(-1);
            stride = v["byteStride"].AsInt(0);
            if (off < 0 || len < 0 || off + len > data.Length) throw new SplatFormatException("glTF: buffer view " + index + " points outside its buffer (file truncated).");
            offset = (int)off; length = (int)len;
        }

        /// <summary>Reads an accessor as floats, applying integer normalisation when the accessor (or the semantic) asks for it.</summary>
        float[] Accessor(Ctx c, int index, int comps, bool normaliseIntegers)
        {
            JsonValue a = c.Root["accessors"][index];
            if (!a.IsObject) throw new SplatFormatException("glTF: accessor " + index + " does not exist.");
            if (a.Has("sparse")) throw new SplatFormatException("glTF: sparse accessors are not supported for gaussian data.");
            string type = a["type"].AsString("");
            int fileComps = type == "SCALAR" ? 1 : type == "VEC2" ? 2 : type == "VEC3" ? 3 : type == "VEC4" ? 4 : 0;
            if (fileComps != comps) throw new SplatFormatException("glTF: accessor " + index + " is " + type + ", expected " + comps + " component(s).");
            int ct = a["componentType"].AsInt(0);
            long count = a["count"].AsLong(-1);
            SplatLoaderRegistry.CheckCount("glTF", count, 0, 0, c.Options);
            int size = ct == 5120 || ct == 5121 ? 1 : ct == 5122 || ct == 5123 ? 2 : ct == 5125 || ct == 5126 ? 4 : 0;
            if (size == 0) throw new SplatFormatException("glTF: accessor " + index + " has an unknown component type.");
            if (a["bufferView"].AsInt(-1) < 0) throw new SplatFormatException("glTF: accessor " + index + " has no data.");
            View(c, a["bufferView"].AsInt(-1), out byte[] d, out int vo, out int vl, out int stride);
            long off = a["byteOffset"].AsLong(0);
            int elem = size * comps;
            if (stride == 0) stride = elem;
            if (off < 0 || stride < elem || (count > 0 && off + (count - 1) * stride + elem > vl))
                throw new SplatFormatException("glTF: accessor " + index + " reads past its buffer view (file truncated).");
            bool norm = a["normalized"].AsBool(false) || (normaliseIntegers && ct != 5126);
            var r = new float[count * comps];
            for (long i = 0; i < count; i++)
            {
                int o = vo + (int)off + (int)(i * stride);
                for (int k = 0; k < comps; k++, o += size)
                {
                    float v;
                    switch (ct)
                    {
                        case 5126: v = Bits.F32(d, o); break;
                        case 5121: v = norm ? d[o] / 255f : d[o]; break;
                        case 5120: v = norm ? Math.Max((sbyte)d[o] / 127f, -1f) : (sbyte)d[o]; break;
                        case 5123: v = norm ? Bits.U16(d, o) / 65535f : Bits.U16(d, o); break;
                        case 5122: v = norm ? Math.Max((short)Bits.U16(d, o) / 32767f, -1f) : (short)Bits.U16(d, o); break;
                        default: v = Bits.U32(d, o); break;
                    }
                    r[i * comps + k] = v;
                }
            }
            return r;
        }
    }
}
