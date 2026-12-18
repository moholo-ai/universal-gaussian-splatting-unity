// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// Depth sort in a web worker. A browser build has no threads, and a sort of millions of gaussians on the page's
// main thread costs frames; the worker keeps a copy of the centres and returns a draw order for a view direction.
// The order follows the same rule as the C# DepthSorter: a stable counting sort, key 0 = farthest, keys spaced by
// relative depth (the bit pattern of a positive float). Every product and sum is rounded to a float as the C# code
// rounds it, so both give the same keys.
mergeInto(LibraryManager.library, {
  MoholoSortCreate: function () {
    try {
      if (!Module.moholoSort) {
        // The worker. With a cluster table and an eye (see SplatClusterCuller: the same conservative rule as the vertex stage,
        // widened by the angle and distance the camera may still travel while this order is on screen) only gaussians of
        // clusters the camera may see are ordered and returned; the answer then holds fewer entries than there are gaussians.
        var code = [
          "var pos=null,n=0,keys=null,hist=null,idx=null,cs=null,cb=null,cn=0;var fb=new Float32Array(1),ub=new Uint32Array(fb.buffer);",
          "function outside(E,r,m,sg,cx,cy,cz,ex,ey,ez){var a0=sg*E[r]-m*E[8],a1=sg*E[r+1]-m*E[9],a2=sg*E[r+2]-m*E[10],a3=sg*E[r+3]-m*E[11];",
          " var mid=a0*cx+a1*cy+a2*cz+a3,h=Math.abs(a0)*ex+Math.abs(a1)*ey+Math.abs(a2)*ez;return mid-h>1e-4*(Math.abs(mid)+h);}",
          "function widen(m,t,ang){if(!(ang>0))return m;var a=Math.atan(m*t)+ang;return a>=1.553?Infinity:Math.tan(a)/t;}",
          "function seen(E,q,ang,mv){var o=q*7,sig=cb[o+6];if(!(sig<1e30))return true;",
          " var cx=0.5*(cb[o]+cb[o+3]),cy=0.5*(cb[o+1]+cb[o+4]),cz=0.5*(cb[o+2]+cb[o+5]),ex=0.5*(cb[o+3]-cb[o])+mv,ey=0.5*(cb[o+4]-cb[o+1])+mv,ez=0.5*(cb[o+5]-cb[o+2])+mv;",
          " if(!(ex>=0&&ey>=0&&ez>=0)||!(ex<1e30&&ey<1e30&&ez<1e30))return true;",
          " var dc=E[12]*cx+E[13]*cy+E[14]*cz+E[15],de=Math.abs(E[12])*ex+Math.abs(E[13])*ey+Math.abs(E[14])*ez,sl=1e-4*(Math.abs(dc)+de)+1e-6;",
          " var R=Math.hypot(cx-E[24],cy-E[25],cz-E[26])+Math.hypot(ex,ey,ez),rs=ang>0?R*Math.sin(Math.min(ang,1.5708)):0;",
          " if(dc+de+sl+rs<E[16])return false;var dmin=Math.max(dc-de-sl-rs,E[16]),s=sig*E[18];",
          " var l1=s*s*E[17]/(dmin*dmin)+E[19],r1=Math.min(Math.sqrt(l1),2048);",
          " var lim=E[23]>0?E[23]:1.3,mx=widen((lim+6.8*r1*E[20])*1.001+1e-4,E[27],ang),my=widen((lim+6.8*r1*E[21])*1.001+1e-4,E[28],ang);",
          " if(mx===Infinity||my===Infinity)return true;",
          " return !(outside(E,0,mx,1,cx,cy,cz,ex,ey,ez)||outside(E,0,mx,-1,cx,cy,cz,ex,ey,ez)||outside(E,4,my,1,cx,cy,cz,ex,ey,ez)||outside(E,4,my,-1,cx,cy,cz,ex,ey,ez));}",
          "onmessage=function(e){var d=e.data;if(d.positions){pos=d.positions;n=d.count;cs=null;cb=null;cn=0;return;}",
          "if(d.clusterStart){cs=d.clusterStart;cb=d.clusterBounds;cn=d.clusters;return;}",
          "var t0=performance.now(),bins=1<<d.bits,top=bins-1,i,j,p,z,k,F=Math.fround,v=n;",
          "if(!keys||keys.length<n)keys=new Uint32Array(n);",
          "if(!hist||hist.length!==bins)hist=new Int32Array(bins);else hist.fill(0);",
          // the gaussians to order: all, or those of the clusters the eye may see (packed index order kept, so the sort stays stable)
          "var E=d.eye,cull=!!(E&&cs&&cn>0&&E[22]<0.5);",
          "if(cull){if(!idx||idx.length<n)idx=new Uint32Array(n);v=0;for(var q=0;q<cn;q++){if(!seen(E,q,d.ang,d.move))continue;var a=cs[q],b=q+1<cn?cs[q+1]:n;for(i=a;i<b;i++)idx[v++]=i;}}",
          "var out=new Float32Array(v),ax=F(d.ax),ay=F(d.ay),az=F(d.az),aw=F(d.aw),lo=Infinity,hi=-Infinity;",
          "for(j=0;j<v;j++){i=cull?idx[j]:j;p=i*3;z=F(F(F(F(pos[p]*ax)+F(pos[p+1]*ay))+F(pos[p+2]*az))+aw);if(z<lo)lo=z;if(z>hi)hi=z;}",
          "var range=F(hi-lo);",
          "if(!(range>0)||!isFinite(range)){for(j=0;j<v;j++)out[j]=cull?idx[j]:j;}else{",
          "if(hi>0){var near=Math.max(lo,F(hi/262144));if(!(near>0))near=1.401298464324817e-45;",
          "fb[0]=near;var nb=ub[0];fb[0]=hi;var span=ub[0]-nb,sc=span>0?F(top/F(span)):0;",
          "for(j=0;j<v;j++){i=cull?idx[j]:j;p=i*3;z=F(F(F(F(pos[p]*ax)+F(pos[p+1]*ay))+F(pos[p+2]*az))+aw);",
          "if(!(z>0))k=(z<=0)?top:0;else{fb[0]=z;var b2=ub[0];if(b2<=nb)k=top;else{var q2=F(F(b2-nb)*sc);k=top-(q2>=top?top:(q2>>>0));}}",
          "keys[j]=k;hist[k]++;}}",
          "else{var s=F(top/F(range));for(j=0;j<v;j++){i=cull?idx[j]:j;p=i*3;z=F(F(F(F(pos[p]*ax)+F(pos[p+1]*ay))+F(pos[p+2]*az))+aw);",
          "var kk=F(F(hi-z)*s);k=kk>=0?(kk>=top?top:(kk>>>0)):0;keys[j]=k;hist[k]++;}}",
          "var run=0,c;for(i=0;i<bins;i++){c=hist[i];hist[i]=run;run+=c;}",
          "for(j=0;j<v;j++)out[hist[keys[j]]++]=cull?idx[j]:j;}",
          "postMessage({order:out,count:n,ms:performance.now()-t0},[out.buffer]);};"
        ].join("\n");
        Module.moholoSort = { next: 1, items: {}, url: URL.createObjectURL(new Blob([code], { type: "text/javascript" })) };
      }
      var m = Module.moholoSort, id = m.next++;
      var it = { worker: new Worker(m.url), busy: false, result: null, resultCount: 0, visible: 0, ms: 0, count: 0, failed: false };
      it.worker.onmessage = function (e) { it.busy = false; it.result = e.data.order; it.resultCount = e.data.count; it.ms = e.data.ms; };
      it.worker.onerror = function () { it.failed = true; it.busy = false; };
      m.items[id] = it;
      return id;
    } catch (e) { return 0; }
  },

  // copies count * 3 floats; the worker keeps the copy until the next call
  MoholoSortSetPositions: function (id, ptr, count) {
    var it = Module.moholoSort && Module.moholoSort.items[id];
    if (!it || it.failed) return;
    var copy = HEAPF32.slice(ptr >>> 2, (ptr >>> 2) + count * 3);
    it.count = count;
    it.worker.postMessage({ positions: copy, count: count }, [copy.buffer]);
  },

  // the cluster table of the positions sent last (SplatClusters: first gaussian of each cluster, 7 floats of bounds each)
  MoholoSortSetClusters: function (id, startPtr, boundsPtr, clusters) {
    var it = Module.moholoSort && Module.moholoSort.items[id];
    if (!it || it.failed) return;
    var start = HEAP32.slice(startPtr >>> 2, (startPtr >>> 2) + clusters), bounds = HEAPF32.slice(boundsPtr >>> 2, (boundsPtr >>> 2) + clusters * 7);
    it.worker.postMessage({ clusterStart: start, clusterBounds: bounds, clusters: clusters }, [start.buffer, bounds.buffer]);
  },

  // As MoholoSortRequest, but only gaussians of clusters the eye (29 floats, see SplatClusterCuller.Pack and
  // UniversalGaussianRenderer.Packed.cs) may see are ordered: the frustum is widened by `ang` radians and every box by `move`
  MoholoSortRequestCull: function (id, ax, ay, az, aw, bits, eyePtr, ang, move) {
    var it = Module.moholoSort && Module.moholoSort.items[id];
    if (!it || it.failed || it.busy) return 0;
    it.busy = true; it.result = null;
    var eye = HEAPF32.slice(eyePtr >>> 2, (eyePtr >>> 2) + 29);
    it.worker.postMessage({ ax: ax, ay: ay, az: az, aw: aw, bits: bits, eye: eye, ang: ang, move: move });
    return 1;
  },

  // entries in the order taken last (fewer than the gaussians when the request culled)
  MoholoSortVisible: function (id) {
    var it = Module.moholoSort && Module.moholoSort.items[id];
    return it ? it.visible : 0;
  },

  // 1 = the request was sent, 0 = the worker is still busy or unusable
  MoholoSortRequest: function (id, ax, ay, az, aw, bits) {
    var it = Module.moholoSort && Module.moholoSort.items[id];
    if (!it || it.failed || it.busy) return 0;
    it.busy = true; it.result = null;
    it.worker.postMessage({ ax: ax, ay: ay, az: az, aw: aw, bits: bits });
    return 1;
  },

  // 1 = an order for `count` gaussians was copied to orderPtr (MoholoSortVisible entries), 0 = not ready, -1 = the worker
  // failed, 2 = an order arrived but for another count (dropped)
  MoholoSortPoll: function (id, orderPtr, count) {
    var it = Module.moholoSort && Module.moholoSort.items[id];
    if (!it || it.failed) return -1;
    if (!it.result) return 0;
    var r = it.result; it.result = null;
    if (it.resultCount !== count || r.length > count) return 2;
    HEAPF32.set(r, orderPtr >>> 2);
    it.visible = r.length;
    return 1;
  },

  // As MoholoSortPoll, but the order goes straight from the worker's array into the order texture (a float texture of
  // `width` texels per row): no copy through the heap and no second copy inside the engine, which for millions of
  // gaussians is what stalls a frame. 3 = the texture is not known here (nothing is consumed: use MoholoSortPoll).
  MoholoSortPollTexture: function (id, texture, width, count) {
    var it = Module.moholoSort && Module.moholoSort.items[id];
    if (!it || it.failed) return -1;
    if (!it.result) return 0;
    var tex = (typeof GL !== "undefined" && GL.textures) ? GL.textures[texture] : null;
    var gl = (typeof GLctx !== "undefined") ? GLctx : null;
    if (!tex || !gl || !gl.texSubImage2D || width <= 0) return 3;
    var r = it.result; it.result = null;
    if (it.resultCount !== count || r.length > count) return 2;
    it.visible = r.length; count = r.length;
    // leave the engine's GL state as it was
    var boundTex = gl.getParameter(gl.TEXTURE_BINDING_2D);
    var pbo = gl.getParameter(gl.PIXEL_UNPACK_BUFFER_BINDING);
    // UNPACK_ROW_LENGTH is the one unpack parameter the browser does not keep on the page's side: reading it is a
    // synchronous round trip to the GPU process (37 us on an RTX 4090 node, once per order). Keep a shadow copy of it
    // instead, from the first read and from every later pixelStorei of the context (the engine's calls included).
    if (gl.__moholoRowLen === undefined) {
      gl.__moholoRowLen = gl.getParameter(gl.UNPACK_ROW_LENGTH);
      var store = gl.pixelStorei;
      gl.pixelStorei = function (p, v) { if (p === 0x0CF2) gl.__moholoRowLen = v; return store.call(gl, p, v); };
    }
    var align = gl.getParameter(gl.UNPACK_ALIGNMENT), rowLen = gl.__moholoRowLen;
    var skipRows = gl.getParameter(gl.UNPACK_SKIP_ROWS), skipPix = gl.getParameter(gl.UNPACK_SKIP_PIXELS);
    var flipY = gl.getParameter(gl.UNPACK_FLIP_Y_WEBGL), premul = gl.getParameter(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL);
    if (flipY) gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    if (premul) gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    if (pbo) gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, null);
    if (align !== 4) gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4);
    if (rowLen !== 0) gl.pixelStorei(gl.UNPACK_ROW_LENGTH, 0);
    if (skipRows !== 0) gl.pixelStorei(gl.UNPACK_SKIP_ROWS, 0);
    if (skipPix !== 0) gl.pixelStorei(gl.UNPACK_SKIP_PIXELS, 0);
    gl.bindTexture(gl.TEXTURE_2D, tex);
    var rows = Math.floor(count / width), rest = count - rows * width;
    if (rows > 0) gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, width, rows, gl.RED, gl.FLOAT, r, 0);
    if (rest > 0) gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, rows, rest, 1, gl.RED, gl.FLOAT, r, rows * width);
    gl.bindTexture(gl.TEXTURE_2D, boundTex);
    if (align !== 4) gl.pixelStorei(gl.UNPACK_ALIGNMENT, align);
    if (rowLen !== 0) gl.pixelStorei(gl.UNPACK_ROW_LENGTH, rowLen);
    if (skipRows !== 0) gl.pixelStorei(gl.UNPACK_SKIP_ROWS, skipRows);
    if (skipPix !== 0) gl.pixelStorei(gl.UNPACK_SKIP_PIXELS, skipPix);
    if (flipY) gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    if (premul) gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
    if (pbo) gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, pbo);
    return 1;
  },

  MoholoSortMilliseconds: function (id) {
    var it = Module.moholoSort && Module.moholoSort.items[id];
    return it ? it.ms : 0;
  },

  MoholoSortDestroy: function (id) {
    var m = Module.moholoSort, it = m && m.items[id];
    if (!it) return;
    try { it.worker.terminate(); } catch (e) { }
    delete m.items[id];
  }
});
