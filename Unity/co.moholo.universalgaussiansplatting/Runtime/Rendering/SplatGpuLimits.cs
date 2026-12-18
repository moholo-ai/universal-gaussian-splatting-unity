// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// The device's limits for single GPU allocations. Every buffer the renderer sizes by the number of gaussians is checked
    /// against <see cref="MaxBufferBytes"/> before it is created (phones: Adreno allows 128 MB per buffer, which 4.2 million
    /// view records already fill); textures are sized by the packing within SystemInfo.maxTextureSize.
    /// </summary>
    public static class SplatGpuLimits
    {
        /// <summary>For tests: a smaller limit than the device's own (bytes; 0 = the device's), to run the paths of small devices anywhere.</summary>
        public static long MaxBufferBytesOverride;

        /// <summary>Largest single graphics buffer in bytes (SystemInfo.maxGraphicsBufferSize, or the override when it is smaller).</summary>
        public static long MaxBufferBytes
        {
            get
            {
                long d = SystemInfo.maxGraphicsBufferSize;
                if (d <= 0) d = long.MaxValue;
                long o = MaxBufferBytesOverride;
                return o > 0 ? Math.Min(o, d) : d;
            }
        }

        /// <summary>True when a buffer of <paramref name="count"/> elements of <paramref name="stride"/> bytes can be created on this device.</summary>
        public static bool BufferFits(long count, int stride)
        {
            return count >= 0 && stride > 0 && count <= int.MaxValue && count <= MaxBufferBytes / stride;
        }

        /// <summary>Most elements of <paramref name="stride"/> bytes one buffer can hold here.</summary>
        public static long MaxElements(int stride)
        {
            return Math.Min(int.MaxValue, MaxBufferBytes / Math.Max(1, stride));
        }
    }
}
