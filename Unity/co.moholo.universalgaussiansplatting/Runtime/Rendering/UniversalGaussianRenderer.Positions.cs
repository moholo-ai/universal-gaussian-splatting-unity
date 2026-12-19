// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    public sealed partial class UniversalGaussianRenderer
    {
        internal GaussianFrame StreamAttributes { get; private set; }
        ComputeShader _expandPositions;
        GraphicsBuffer[] _uploads;
        int _uploadIndex;
        RenderTexture _motionPositions;
        int _expandKernel;
        Texture ActivePositions { get { return _motionPositions != null ? (Texture)_motionPositions : _positions; } }

        internal void EnablePositionStream(GaussianFrame frame)
        {
            if (!_dataReadable || _packedData || _orderedBy != null || _spatialOrder != null ||
                frame.Count <= 0 || frame.ShDegrees != null || !SystemInfo.supportsComputeShaders ||
                !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBFloat) ||
                12L * frame.Count > SystemInfo.maxGraphicsBufferSize) return;
            if (_expandPositions == null) _expandPositions = Resources.Load<ComputeShader>("MoholoSplatPositions");
            if (_expandPositions == null || !_expandPositions.HasKernel("ExpandPositions")) return;
            _expandKernel = _expandPositions.FindKernel("ExpandPositions");
            if (_expandPositions.IsSupported(_expandKernel)) StreamAttributes = frame;
        }

        internal bool TryUploadPositions(GaussianFrame frame, float[] bounds)
        {
            if (!frame.SharesAttributes(StreamAttributes) || _count != frame.Count || PackedWanted) return false;
            if (_motionPositions == null)
            {
                _motionPositions = new RenderTexture(_positions.width, _positions.height, 0,
                    RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                {
                    name = "Splat motion positions", enableRandomWrite = true, filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
                };
                if (!_motionPositions.Create()) { ReleasePositionStream(); return false; }
                _uploads = new GraphicsBuffer[SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 ? 3 : 1];
                _uploadIndex = 0;
            }
            // Share one position texture across sorting, the compute view pass and direct draws.
            int length = 3 * _count;
            int slot = _uploadIndex;
            _uploadIndex = (slot + 1) % _uploads.Length;
            var buffer = _uploads[slot];
            if (_uploads.Length > 1)
            {
                if (buffer == null) _uploads[slot] = buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured,
                    GraphicsBuffer.UsageFlags.LockBufferForWrite, length, sizeof(float));
                var target = buffer.LockBufferForWrite<float>(0, length);
                try { Unity.Collections.NativeArray<float>.Copy(frame.Positions, 0, target, 0, length); }
                finally { buffer.UnlockBufferAfterWrite<float>(length); }
            }
            else
            {
                if (buffer == null) _uploads[slot] = buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, length, sizeof(float));
                buffer.SetData(frame.Positions, 0, 0, length);
            }
            ComputeShader cs = _expandPositions;
            cs.SetBuffer(_expandKernel, "_XYZ", buffer);
            cs.SetTexture(_expandKernel, "_OutputPositions", _motionPositions);
            cs.SetInt("_PositionCount", _count);
            cs.SetInt("_PositionWidth", _positions.width);
            cs.Dispatch(_expandKernel, (_positions.width + 15) / 16, (_positions.height + 7) / 8, 1);
            _cpuPositions = frame.Positions;
            _localBounds.SetMinMax(new Vector3(bounds[0], bounds[1], bounds[2]), new Vector3(bounds[3], bounds[4], bounds[5]));
            _dataVersion++;
            return true;
        }

        void ReleasePositionStream()
        {
            StreamAttributes = null;
            if (_uploads != null)
            {
                foreach (var buffer in _uploads) buffer?.Dispose();
                _uploads = null;
            }
            Release(_motionPositions);
            _motionPositions = null;
        }
    }
}
