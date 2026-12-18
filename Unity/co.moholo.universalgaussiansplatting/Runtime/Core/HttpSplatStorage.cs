// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
#if !UNITY_WEBGL || UNITY_EDITOR
using System;
using System.Net;
using System.Net.Http;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Files next to a URL, fetched one by one as they are asked for: the storage of a streamed scene on a server.
    /// Calls block, so they belong on a worker thread. A browser build has no such threads and does not have this class.
    /// </summary>
    public sealed class HttpSplatStorage : ISplatStorage
    {
        static readonly HttpClient s_client = Create();
        static HttpClient Create()
        {
            var c = new HttpClient();
            c.Timeout = TimeSpan.FromSeconds(120);
            return c;
        }

        readonly string _base, _main, _query;
        /// <summary>Largest file this storage will download (a server must not be able to fill the memory).</summary>
        public long MaxBytes = 1L << 30;
        long _bytes;
        /// <summary>Bytes downloaded so far.</summary>
        public long BytesDownloaded { get { return System.Threading.Interlocked.Read(ref _bytes); } }

        public HttpSplatStorage(string url)
        {
            if (string.IsNullOrEmpty(url) || !(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                throw new SplatFormatException("Not an http(s) URL: " + url);
            int q = url.IndexOf('?');
            _query = q >= 0 ? url.Substring(q) : "";
            string path = q >= 0 ? url.Substring(0, q) : url;
            int slash = path.LastIndexOf('/');
            if (slash < 8 || slash == path.Length - 1) throw new SplatFormatException("The URL names no file: " + url);
            _base = path.Substring(0, slash + 1); _main = path.Substring(slash + 1);
        }

        public string MainName { get { return _main; } }
        public byte[] ReadMain() { return Get(_base + _main + _query, _main); }

        static string Clean(string relativeName)
        {
            if (string.IsNullOrEmpty(relativeName)) return null;
            string rel = relativeName.Replace('\\', '/');
            // files below the index only: a scene must not be able to make the player fetch from anywhere else
            if (rel.StartsWith("/") || rel.Contains("..") || rel.Contains(":") || rel.Contains("?") || rel.Contains("#")) return null;
            return rel;
        }

        public bool Exists(string relativeName)
        {
            string rel = Clean(relativeName);
            if (rel == null) return false;
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Head, _base + rel + _query))
                using (HttpResponseMessage res = s_client.SendAsync(req).GetAwaiter().GetResult())
                    return res.IsSuccessStatusCode;
            }
            catch (HttpRequestException) { return false; }
            catch (System.Threading.Tasks.TaskCanceledException) { return false; }
        }

        public byte[] Read(string relativeName)
        {
            string rel = Clean(relativeName);
            if (rel == null) throw new SplatFormatException("The scene references '" + relativeName + "', which is not below its own address.");
            return Get(_base + rel + _query, relativeName);
        }

        byte[] Get(string url, string what)
        {
            Exception last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using (HttpResponseMessage res = s_client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                    {
                        if (res.StatusCode == HttpStatusCode.NotFound) throw new SplatFormatException("The server has no '" + what + "' (404).");
                        if (!res.IsSuccessStatusCode) { last = new System.IO.IOException("HTTP " + (int)res.StatusCode); continue; }
                        long? length = res.Content.Headers.ContentLength;
                        if (length.HasValue && length.Value > MaxBytes) throw new SplatFormatException("'" + what + "' is " + length.Value + " bytes, more than this player downloads in one piece.");
                        byte[] data = res.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                        if (data.LongLength > MaxBytes) throw new SplatFormatException("'" + what + "' is larger than this player downloads in one piece.");
                        System.Threading.Interlocked.Add(ref _bytes, data.LongLength);
                        return data;
                    }
                }
                catch (HttpRequestException e) { last = e; }
                catch (System.Threading.Tasks.TaskCanceledException e) { last = e; }
                catch (System.IO.IOException e) { last = e; }
                System.Threading.Thread.Sleep(200 << attempt);
            }
            throw new System.IO.IOException("Could not download '" + what + "': " + (last != null ? last.Message : "unknown error"));
        }
    }
}
#endif
