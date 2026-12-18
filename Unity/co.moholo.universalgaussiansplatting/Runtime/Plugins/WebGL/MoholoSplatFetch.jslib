// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// Downloads a file straight into an array the player allocated with the file's exact size. The engine's download grows
// its buffer as data arrives and then copies it, about 2.7 times the file at the peak; a page's memory is limited (about
// 1 GB in a 32-bit browser), and a 6.1M-gaussian PLY is 417 MB. The size comes from Content-Length; without it the player
// uses the engine's download instead.
mergeInto(LibraryManager.library, {
  // starts the request; returns an id (0 = fetch unavailable)
  MoholoFetchStart: function (urlPtr) {
    if (typeof fetch !== "function") return 0;
    var F = Module.moholoFetch || (Module.moholoFetch = { next: 1, items: {} });
    var id = F.next++, it = { state: 0, length: -1, got: 0, reader: null, error: "", dst: 0 };
    F.items[id] = it;
    fetch(UTF8ToString(urlPtr)).then(function (r) {
      if (!r.ok) { it.state = -1; it.error = "HTTP " + r.status; return; }
      var len = r.headers.get("Content-Length"), enc = r.headers.get("Content-Encoding");
      if (len === null || (enc && enc !== "identity") || !r.body || !r.body.getReader) { it.state = -2; it.error = "no length"; try { r.body && r.body.cancel(); } catch (e) {} return; }
      it.length = +len; it.reader = r.body.getReader(); it.state = 1;
    }, function (e) { it.state = -1; it.error = String(e); });
    return id;
  },
  // 0 = waiting for the headers, 1 = length known (MoholoFetchLength), 2 = all bytes written, 3 = writing, negative = failed
  // (-2: no Content-Length, use another download)
  MoholoFetchState: function (id) { var it = Module.moholoFetch && Module.moholoFetch.items[id]; return it ? it.state : -1; },
  MoholoFetchLength: function (id) { var it = Module.moholoFetch.items[id]; return it ? it.length : -1; },
  // streams the body into dst (length bytes, allocated by the caller and kept alive until the state is 2 or negative)
  MoholoFetchRead: function (id, dst) {
    var it = Module.moholoFetch.items[id];
    if (!it || it.state !== 1) return 0;
    it.state = 3; it.dst = dst >>> 0;
    function pump() {
      it.reader.read().then(function (c) {
        if (c.done) { it.state = it.got === it.length ? 2 : -1; if (it.state < 0) it.error = "short body"; return; }
        var v = c.value, n = Math.min(v.length, it.length - it.got);
        if (n > 0) HEAPU8.set(n === v.length ? v : v.subarray(0, n), it.dst + it.got); // the heap view is looked up for each chunk: it may have grown
        it.got += n;
        pump();
      }, function (e) { it.state = -1; it.error = String(e); });
    }
    pump();
    return 1;
  },
  MoholoFetchFree: function (id) { var F = Module.moholoFetch; if (F && F.items[id]) { try { if (F.items[id].reader) F.items[id].reader.cancel(); } catch (e) {} delete F.items[id]; } },
});
