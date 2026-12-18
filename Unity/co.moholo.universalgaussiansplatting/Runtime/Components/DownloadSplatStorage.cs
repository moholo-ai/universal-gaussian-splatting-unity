// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.IO;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine.Networking;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// The bytes of a finished download, read where the request holds them. Formats that read in pieces (binary PLY, .splat)
    /// stream from that buffer, so a downloaded file is in memory once instead of twice (a browser page has a fixed memory
    /// ceiling: 6.1M gaussians as a PLY are 417 MB). Formats that need an array get a copy, made on first use; once the
    /// source is open the request's buffer is then given back. Owns the request until disposed.
    /// </summary>
    sealed unsafe class DownloadSplatStorage : ISplatStorage, ISplatStreamStorage, IDisposable
    {
        UnityWebRequest _request;
        byte* _bytes;
        readonly long _length;
        readonly string _name;
        byte[] _copy;

        public DownloadSplatStorage(UnityWebRequest finished, string name)
        {
            _request = finished; _name = name ?? "";
            NativeArray<byte>.ReadOnly data = finished.downloadHandler.nativeData;
            _length = data.Length;
            _bytes = _length > 0 ? (byte*)data.GetUnsafeReadOnlyPtr() : null;
        }

        public string MainName { get { return _name; } }
        public long MainLength { get { return _length; } }

        public byte[] ReadMain()
        {
            if (_copy != null) return _copy;
            if (_request == null) throw new SplatFormatException("The download of '" + _name + "' was already released.");
            if (_length > int.MaxValue - 64) throw new SplatFormatException("'" + _name + "' is larger than 2 GB; only formats read in pieces open it.");
            var c = new byte[_length];
            if (_length > 0) fixed (byte* dst = c) Buffer.MemoryCopy(_bytes, dst, _length, _length);
            return _copy = c;
        }

        public Stream OpenMain()
        {
            if (_request == null) return new MemoryStream(ReadMain(), false);
            return new UnmanagedMemoryStream(_bytes, _length, _length, FileAccess.Read);
        }

        public bool Exists(string relativeName) { return false; }
        public byte[] Read(string relativeName) { throw new SplatFormatException("The file references '" + relativeName + "', which a single download does not provide."); }

        /// <summary>After the source is open: when the format took a copy, the request's buffer is not read again.</summary>
        public void ReleaseIfCopied()
        {
            if (_copy != null) ReleaseRequest();
        }

        void ReleaseRequest()
        {
            if (_request != null) { _request.Dispose(); _request = null; _bytes = null; }
        }

        public void Dispose() { ReleaseRequest(); _copy = null; }
    }
}
