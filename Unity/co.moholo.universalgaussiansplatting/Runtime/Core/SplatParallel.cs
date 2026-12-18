// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using System.Threading.Tasks;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Runs a loop over [0, count) in chunks on several threads when that pays (large counts, a platform with threads),
    /// and on the calling thread otherwise. The body gets a half-open range and must only write what belongs to it.
    /// An error in a chunk reaches the caller as the error itself, not wrapped.
    /// </summary>
    public static class SplatParallel
    {
        /// <summary>Items per chunk; a count at or below it runs on the calling thread.</summary>
        public const int Chunk = 32768;

        /// <summary>Calls <paramref name="body"/>(from, to) for consecutive ranges that together cover [0, count).</summary>
        public static void For(int count, Action<int, int> body)
        {
            if (count <= 0) return;
            int chunks = (count + Chunk - 1) / Chunk;
            int threads = Math.Min(DepthSorter.MaxThreads, chunks);
            if (threads <= 1) { body(0, count); return; }
            try
            {
                Parallel.For(0, chunks, new ParallelOptions { MaxDegreeOfParallelism = threads },
                    c => body(c * Chunk, Math.Min(count, (c + 1) * Chunk)));
            }
            catch (AggregateException e)
            {
                Exception inner = e.Flatten().InnerException;
                if (inner != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
                throw;
            }
        }
    }
}
