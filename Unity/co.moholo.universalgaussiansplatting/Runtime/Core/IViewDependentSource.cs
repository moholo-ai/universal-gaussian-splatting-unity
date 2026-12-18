// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// A source whose gaussians depend on where the viewer is: a streamed scene with levels of detail keeps only what the
    /// view needs, inside a budget. The player tells it the viewer's place every frame and shows each new frame it offers.
    /// </summary>
    public interface IViewDependentSource
    {
        /// <summary>The viewer's position in the data's own space. Cheap; call it every frame.</summary>
        void SetView(double x, double y, double z);
        /// <summary>Most gaussians the source may show at once.</summary>
        int Budget { get; set; }
        /// <summary>Goes up each time a new frame is ready to be taken.</summary>
        int FrameVersion { get; }
        /// <summary>The newest frame, or null when there is none since the last call. The caller owns it until it releases it.</summary>
        GaussianFrame AcquireFrame();
        /// <summary>Gives a frame back once it is no longer shown, so that its arrays can be used again.</summary>
        void ReleaseFrame(GaussianFrame frame);
        /// <summary>Bounds of everything the source can show, in data space: min x, y, z, max x, y, z.</summary>
        float[] SceneBounds { get; }
        /// <summary>How much of what the current view wants is in memory, 0..1.</summary>
        double Progress { get; }
    }
}
