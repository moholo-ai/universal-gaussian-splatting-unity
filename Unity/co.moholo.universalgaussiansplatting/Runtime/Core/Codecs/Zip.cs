// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Collections.Generic;
using System.Text;

namespace Moholo.UniversalGaussianSplatting.Codecs
{
    /// <summary>
    /// Read-only ZIP archive over a byte array: stored and deflated entries, read through the
    /// central directory. Enough for .sog and .usdz bundles; no encryption, no ZIP64, no spanning.
    /// </summary>
    public sealed class ZipArchive
    {
        public sealed class Entry
        {
            public string Name; public int Method; public long CompressedSize, Size, HeaderOffset;
        }

        readonly byte[] _d;
        readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        readonly List<Entry> _order = new List<Entry>();

        public IReadOnlyList<Entry> Entries { get { return _order; } }

        public static bool LooksLikeZip(byte[] d, int n)
        {
            return n >= 4 && d[0] == 0x50 && d[1] == 0x4B && (d[2] == 3 || d[2] == 5) && (d[3] == 4 || d[3] == 6);
        }

        static SplatFormatException Bad(string why) { return new SplatFormatException("ZIP archive is corrupt (" + why + ")."); }

        public ZipArchive(byte[] data)
        {
            _d = data ?? throw Bad("no data");
            if (data.Length < 22) throw Bad("too small");
            // end-of-central-directory record: search backwards over a possible comment
            int eocd = -1;
            for (int i = data.Length - 22, stop = Math.Max(0, data.Length - 22 - 65535); i >= stop; i--)
                if (data[i] == 0x50 && data[i + 1] == 0x4B && data[i + 2] == 5 && data[i + 3] == 6) { eocd = i; break; }
            if (eocd < 0) throw Bad("no end record; the file may be truncated");
            int count = Bits.U16(data, eocd + 10);
            long cdSize = Bits.U32(data, eocd + 12), cdOffset = Bits.U32(data, eocd + 16);
            if (count == 0xFFFF || cdOffset == 0xFFFFFFFFu) throw new SplatFormatException("ZIP64 archives are not supported.");
            if (cdOffset + cdSize > eocd) throw Bad("central directory out of range");
            var r = new ByteReader(data, (int)cdOffset, (int)cdSize);
            for (int i = 0; i < count; i++)
            {
                if (r.U32() != 0x02014B50u) throw Bad("bad directory entry");
                r.Skip(4);
                int flags = r.U16(), method = r.U16();
                r.Skip(8);
                long csize = r.U32(), size = r.U32();
                int nameLen = r.U16(), extraLen = r.U16(), commentLen = r.U16();
                r.Skip(8);
                long local = r.U32();
                r.Need(nameLen);
                string name = Encoding.UTF8.GetString(data, r.Pos, nameLen).Replace('\\', '/');
                r.Skip(nameLen + extraLen + commentLen);
                if ((flags & 1) != 0) throw new SplatFormatException("Encrypted ZIP archives are not supported.");
                var e = new Entry { Name = name, Method = method, CompressedSize = csize, Size = size, HeaderOffset = local };
                _entries[name] = e; _order.Add(e);
            }
        }

        public bool Contains(string name) { return _entries.ContainsKey(name); }

        public byte[] Read(string name, long maxSize)
        {
            Entry e;
            if (!_entries.TryGetValue(name, out e)) throw new SplatFormatException("The archive has no entry '" + name + "'.");
            if (e.Size > maxSize) throw new SplatFormatException("Archive entry '" + name + "' is larger than the allowed size.");
            var r = new ByteReader(_d);
            r.Seek(e.HeaderOffset);
            if (r.U32() != 0x04034B50u) throw Bad("bad local header for '" + name + "'");
            r.Skip(22);
            int nameLen = r.U16(), extraLen = r.U16();
            r.Skip(nameLen + extraLen);
            r.Need(e.CompressedSize);
            if (e.Method == 0)
            {
                if (e.CompressedSize != e.Size) throw Bad("stored entry size mismatch");
                var o = new byte[e.Size];
                Buffer.BlockCopy(_d, r.Pos, o, 0, o.Length);
                return o;
            }
            if (e.Method == 8)
            {
                byte[] o = Inflate.Raw(_d, r.Pos, (int)e.CompressedSize, e.Size, maxSize);
                if (o.Length != e.Size) throw Bad("entry '" + name + "' inflates to the wrong size");
                return o;
            }
            throw new SplatFormatException("Archive entry '" + name + "' uses compression method " + e.Method + ", which is not supported.");
        }
    }

    /// <summary>Presents a ZIP archive's entries as sibling files.</summary>
    public sealed class ZipSplatStorage : ISplatStorage
    {
        readonly ZipArchive _zip; readonly string _main; readonly string _prefix; readonly long _max;

        public ZipSplatStorage(ZipArchive zip, string mainEntry, long maxEntrySize)
        {
            _zip = zip; _main = mainEntry; _max = maxEntrySize;
            int slash = mainEntry.LastIndexOf('/');
            _prefix = slash >= 0 ? mainEntry.Substring(0, slash + 1) : "";
        }

        public string MainName { get { return _main.Substring(_prefix.Length); } }
        public byte[] ReadMain() { return _zip.Read(_main, _max); }
        public bool Exists(string relativeName) { return relativeName != null && _zip.Contains(_prefix + relativeName.Replace('\\', '/')); }
        public byte[] Read(string relativeName)
        {
            if (!Exists(relativeName)) throw new SplatFormatException("The archive references '" + relativeName + "', which it does not contain.");
            return _zip.Read(_prefix + relativeName.Replace('\\', '/'), _max);
        }
    }
}
