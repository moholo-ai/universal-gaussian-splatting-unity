// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// The only exception a loader lets escape for a bad input. The message is written for the
    /// person who dropped the file: what is wrong and, where possible, what to do about it.
    /// </summary>
    public sealed class SplatFormatException : Exception
    {
        public SplatFormatException(string message) : base(message) { }
        public SplatFormatException(string message, Exception inner) : base(message, inner) { }
    }
}
