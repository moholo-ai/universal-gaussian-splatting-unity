// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// The depth sort of a browser build, run in a web worker (Plugins/WebGL/MoholoSplatSort.jslib) so the page's main
    /// thread keeps rendering while millions of gaussians are ordered. Same ordering rule as <see cref="DepthSorter"/>.
    /// </summary>
    internal static unsafe class WebSortWorker
    {
        [DllImport("__Internal")] static extern int MoholoSortCreate();
        [DllImport("__Internal")] static extern void MoholoSortSetPositions(int id, float* positions, int count);
        [DllImport("__Internal")] static extern int MoholoSortRequest(int id, float ax, float ay, float az, float aw, int bits);
        [DllImport("__Internal")] static extern int MoholoSortPoll(int id, float* order, int count);
        [DllImport("__Internal")] static extern int MoholoSortPollTexture(int id, int texture, int width, int count);
        [DllImport("__Internal")] static extern float MoholoSortMilliseconds(int id);
        [DllImport("__Internal")] static extern void MoholoSortDestroy(int id);
        [DllImport("__Internal")] static extern void MoholoSortSetClusters(int id, int* start, float* bounds, int clusters);
        [DllImport("__Internal")] static extern int MoholoSortRequestCull(int id, float ax, float ay, float az, float aw, int bits, float* eye, float ang, float move);
        [DllImport("__Internal")] static extern int MoholoSortVisible(int id);

        /// <summary>A new worker, or 0 when the browser refuses one.</summary>
        public static int Create() { return MoholoSortCreate(); }

        public static void SetPositions(int id, float[] positions, int count)
        {
            if (positions == null || positions.Length < count * 3) return;
            fixed (float* p = positions) MoholoSortSetPositions(id, p, count);
        }

        public static bool Request(int id, float ax, float ay, float az, float aw, int bits) { return MoholoSortRequest(id, ax, ay, az, aw, bits) == 1; }

        /// <summary>1 = <paramref name="order"/> holds a new order, 0 = not ready, 2 = an order for another count was dropped, -1 = the worker failed.</summary>
        public static int Poll(int id, float[] order, int count)
        {
            if (order == null || order.Length < count) return 2;
            fixed (float* o = order) return MoholoSortPoll(id, o, count);
        }

        /// <summary>
        /// As <see cref="Poll"/>, but the order is written straight into the order texture on the GPU (no copy through the
        /// managed arrays). 3 = not possible for this texture; nothing was consumed, call <see cref="Poll"/>.
        /// </summary>
        public static int PollToTexture(int id, UnityEngine.Texture2D order, int count)
        {
            if (order == null) return 3;
            long native = order.GetNativeTexturePtr().ToInt64();
            if (native <= 0 || native > int.MaxValue) return 3;
            return MoholoSortPollTexture(id, (int)native, order.width, count);
        }

        public static double Milliseconds(int id) { return MoholoSortMilliseconds(id); }

        /// <summary>The cluster table of the positions sent last (see <see cref="SplatClusters"/>).</summary>
        public static void SetClusters(int id, SplatClusters c)
        {
            if (c == null || c.Count <= 0) return;
            fixed (int* s = c.Start) fixed (float* b = c.Bounds) MoholoSortSetClusters(id, s, b, c.Count);
        }

        /// <summary>As <see cref="Request"/>, ordering only the clusters the eye (29 floats) may see, the view widened by <paramref name="ang"/> radians and every box by <paramref name="move"/>.</summary>
        public static bool RequestCull(int id, float ax, float ay, float az, float aw, int bits, float[] eye, float ang, float move)
        {
            fixed (float* e = eye) return MoholoSortRequestCull(id, ax, ay, az, aw, bits, e, ang, move) == 1;
        }

        /// <summary>Entries of the order taken last.</summary>
        public static int Visible(int id) { return MoholoSortVisible(id); }
        public static void Destroy(int id) { if (id > 0) MoholoSortDestroy(id); }
    }
}
#endif
