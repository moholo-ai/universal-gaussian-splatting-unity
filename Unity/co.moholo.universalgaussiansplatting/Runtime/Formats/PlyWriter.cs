// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.IO;
using System.Text;

namespace Moholo.UniversalGaussianSplatting.Formats
{
    /// <summary>
    /// Writes a frame as a gaussian-splatting PLY (binary little endian; the layout of the reference implementation:
    /// x y z, normals, f_dc, f_rest channel by channel, opacity before the sigmoid, log scales, rotation w x y z).
    /// What <see cref="PlyLoader"/> reads back is the frame that was written, to float precision.
    /// </summary>
    public static class PlyWriter
    {
        public static void Write(string path, GaussianFrame f)
        {
            using (var s = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20)) Write(s, f);
        }

        public static void Write(Stream stream, GaussianFrame f)
        {
            if (f == null) throw new ArgumentNullException(nameof(f));
            int rest = f.ShRest != null ? GaussianFrame.RestCoeffCount(f.ShDegree) : 0, n = f.Count;
            var h = new StringBuilder();
            h.Append("ply\nformat binary_little_endian 1.0\nelement vertex ").Append(n).Append('\n');
            foreach (string p in new[] { "x", "y", "z", "nx", "ny", "nz", "f_dc_0", "f_dc_1", "f_dc_2" }) h.Append("property float ").Append(p).Append('\n');
            for (int i = 0; i < rest * 3; i++) h.Append("property float f_rest_").Append(i).Append('\n');
            foreach (string p in new[] { "opacity", "scale_0", "scale_1", "scale_2", "rot_0", "rot_1", "rot_2", "rot_3" }) h.Append("property float ").Append(p).Append('\n');
            h.Append("end_header\n");
            byte[] head = Encoding.ASCII.GetBytes(h.ToString());
            stream.Write(head, 0, head.Length);

            int row = 17 + rest * 3; const int Batch = 4096;
            var v = new float[row * Batch]; var bytes = new byte[v.Length * 4];
            for (int at = 0; at < n; at += Batch)
            {
                int m = Math.Min(Batch, n - at);
                for (int j = 0; j < m; j++)
                {
                    int i = at + j, o = j * row, p = i * 3, q = i * 4;
                    v[o] = f.Positions[p]; v[o + 1] = f.Positions[p + 1]; v[o + 2] = f.Positions[p + 2];
                    v[o + 3] = v[o + 4] = v[o + 5] = 0f;
                    v[o + 6] = f.ShDc[p]; v[o + 7] = f.ShDc[p + 1]; v[o + 8] = f.ShDc[p + 2];
                    // the file keeps each colour channel's coefficients together; the frame keeps each coefficient's channels together
                    for (int k = 0; k < rest; k++)
                        for (int c = 0; c < 3; c++) v[o + 9 + c * rest + k] = f.ShRest[(long)i * rest * 3 + k * 3 + c];
                    int b = o + 9 + rest * 3;
                    float a = Math.Min(Math.Max(f.Opacities[i], 1e-7f), 1f - 1e-7f);
                    v[b] = (float)Math.Log(a / (1.0 - a));
                    for (int c = 0; c < 3; c++) v[b + 1 + c] = (float)Math.Log(Math.Max(f.Scales[p + c], 1e-30f));
                    v[b + 4] = f.Rotations[q + 3]; v[b + 5] = f.Rotations[q]; v[b + 6] = f.Rotations[q + 1]; v[b + 7] = f.Rotations[q + 2];
                }
                Buffer.BlockCopy(v, 0, bytes, 0, m * row * 4);
                if (!BitConverter.IsLittleEndian) for (int k = 0; k < m * row * 4; k += 4) Array.Reverse(bytes, k, 4);
                stream.Write(bytes, 0, m * row * 4);
            }
        }
    }
}
