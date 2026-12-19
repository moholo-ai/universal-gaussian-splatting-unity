// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// The packed layout of the vertex-stage draw (browsers): two RGBA32UI texels per gaussian instead of the four float
    /// texels of <see cref="SplatPacking"/>, so a quad corner fetches three texels (order + two) instead of five, and the
    /// draw reads 32 bytes per gaussian instead of 40. Shader: Resources/MoholoSplatPacked.shader, which documents the
    /// layout. The regular packing is uploaded as before and turned into the packed layout on the GPU by one fragment pass
    /// (Resources/MoholoSplatPack.shader; Unity cannot upload integer textures from the CPU on WebGL): positions, scales
    /// and colours keep their exact bits, the rotation is re-quantised as its three smallest components (15 bits each,
    /// finer than the half floats it comes from). A still scene's four upload textures are freed after the pass.
    /// </summary>
    public sealed partial class UniversalGaussianRenderer
    {
        /// <summary>
        /// Global switch of the packed vertex data (test harness, -packed). Null = off (see PackedWanted: a decoding fault
        /// under ANGLE Direct3D 11 is not fixed yet).
        /// Only devices without compute shaders take it (the view pass and the GPU sort read the unpacked textures).
        /// </summary>
        public static bool? PackedVertexData;

        /// <summary>Diagnostics (test harness, -packedDebug): keep the upload textures next to the packed layout so that debugMode 6-9 can draw single values from them.</summary>
        public static bool PackedDebug;
        static readonly int s_posU = Shader.PropertyToID("_SplatPosU"), s_scaleU = Shader.PropertyToID("_SplatScaleU"), s_rotU = Shader.PropertyToID("_SplatRotU"), s_colU = Shader.PropertyToID("_SplatColU");

        void BindPackedDebug(MaterialPropertyBlock props)
        {
            bool on = PackedDebug && _positions != null;
            if (on) { props.SetTexture(s_posU, _positions); props.SetTexture(s_scaleU, _scales); props.SetTexture(s_rotU, _rotations); props.SetTexture(s_colU, _colors); }
            if (on) _material.EnableKeyword("MOHOLO_PACKED_DEBUG"); else _material.DisableKeyword("MOHOLO_PACKED_DEBUG");
        }

        // the packed layout (render targets written by the pack pass) and its size; the upload textures (_positions, _scales,
        // _rotations, _colors) stay only while the data may be written again (animations)
        bool _packedData;
        RenderTexture _packedA, _packedB;
        int _packedW, _packedH;
        static Shader s_packShader;
        Material _packMaterial;

        int DataTexWidth { get { return _packedData ? _packedW : _positions.width; } }
        int DataTexHeight { get { return _packedData ? _packedH : _positions.height; } }
        Texture DrawPositions { get { return _packedData ? (Texture)_packedA : ActivePositions; } }
        Texture DrawColors { get { return _packedData ? (Texture)_packedB : _colors; } }
        bool DataOnGpu { get { return _packedData ? _packedA != null : _positions != null; } }

        static bool PackedWanted
        {
            get
            {
                if (GpuDepthSorter.Supported) return false;
                // Off unless asked for. In hardware Chrome on Windows (ANGLE Direct3D 11, RTX 4090, 2026-11-12) the rotation of the packed
                // layout decodes wrong (reference shots 19-41 dB; software WebGL2 and the unpacked layout are exact there,
                // debugMode 6 with -packedDebug isolates it to the rotation), and it measured no faster than the unpacked
                // draw on that GPU. Kept for the fix and for GPUs where the fetch count matters (not yet measured: the M1).
                bool wanted = PackedVertexData ?? false;
                if (!wanted) return false;
                // written by a fragment pass, read with texel fetches (core in OpenGL ES 3.0 / WebGL2; the format table only
                // reports these as render targets there)
                return SystemInfo.IsFormatSupported(GraphicsFormat.R32G32B32A32_UInt, GraphicsFormatUsage.Render) && SystemInfo.supportedRenderTargetCount >= 2;
            }
        }

        static Shader s_packedShader;

        static Shader LoadSplatShader(bool packed)
        {
            if (!packed) return null;
            if (s_packedShader == null) s_packedShader = Resources.Load<Shader>("MoholoSplatPacked");
            if (s_packedShader == null) s_packedShader = Shader.Find("Hidden/Moholo/SplatPacked");
            return s_packedShader;
        }

        /// <summary>
        /// Global switch of the SH colour pre-pass of the packed draw (test harness, -shColor). Null = off (measured slower
        /// on a desktop GPU); true = on wherever the packed draw runs and half-float targets can be rendered to.
        /// </summary>
        public static bool? ShColorPass;

        /// <summary>True when the last submit drew from the packed layout, and when it took its colour from the SH colour pre-pass. For diagnostics.</summary>
        public bool PackedActive { get { return _packedData; } }
        public bool ShColorActive { get; private set; }

        static readonly int s_shColorId = Shader.PropertyToID("_SplatShColor");
        static readonly int s_camDataId = Shader.PropertyToID("_SplatCamData");
        static Shader s_shColorShader;
        Material _shColorMaterial;
        CommandBuffer _shColorCommands;

        static void ReleaseShColor(CameraState st)
        {
            if (st.ShColor != null) { st.ShColor.Release(); Release(st.ShColor); st.ShColor = null; }
            st.ShColorVersion = -1;
        }

        /// <summary>
        /// The SH colour of every gaussian for this camera's position, evaluated once per gaussian into st.ShColor, so that a
        /// quad's corners read one texel instead of evaluating the bands four times. Runs again only when the camera
        /// position (in the data's space) or the data changed. False = not available here: the draw evaluates SH itself.
        /// </summary>
        bool UpdateShColor(CameraState st, Camera camera, Matrix4x4 toWorld, int degree)
        {
            // off unless asked for: on the RTX 4090 (Chrome, 2026-11-12) the pass cost more than the per-corner SH it saves
            // (skull 247k SH3 3195 vs 3306 fps, horned lizard 786k SH3 1668-1690 vs 1785)
            if (!(ShColorPass ?? false) || IsStereo(camera) || _sh == null) return false;
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)) return false;
            if (_shColorMaterial == null)
            {
                if (s_shColorShader == null) s_shColorShader = Resources.Load<Shader>("MoholoSplatShColor");
                if (s_shColorShader == null || !s_shColorShader.isSupported) return false;
                _shColorMaterial = new Material(s_shColorShader) { name = "Moholo Splat SH Colour", hideFlags = HideFlags.HideAndDontSave };
            }
            int w = DataTexWidth, h = DataTexHeight;
            if (st.ShColor == null || st.ShColor.width != w || st.ShColor.height != h || !st.ShColor.IsCreated())
            {
                ReleaseShColor(st);
                st.ShColor = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                { name = "Splat SH Colour", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, autoGenerateMips = false, hideFlags = HideFlags.HideAndDontSave };
                if (!st.ShColor.Create()) { ReleaseShColor(st); return false; }
            }
            Vector3 eye = toWorld.inverse.MultiplyPoint3x4(camera.transform.position);
            var key = new Vector4(eye.x, eye.y, eye.z, QualitySettings.activeColorSpace == ColorSpace.Linear ? 1f : 0f);
            if (st.ShColorVersion == _dataVersion && st.ShColorKey == key) return true;
            Material m = _shColorMaterial;
            m.SetTexture(SplatShaderIds._SplatPositions, _packedA);
            m.SetTexture(SplatShaderIds._SplatColors, _packedB);
            m.SetTexture(SplatShaderIds._SplatSh, _sh);
            m.SetVector(SplatShaderIds._SplatLayout, new Vector4(w, 0, Math.Max(1, _shWidth), _count));
            m.SetVector(SplatShaderIds._SplatGroupEnd, new Vector4(_groupCount[0], _groupCount[0] + _groupCount[1], _groupCount[0] + _groupCount[1] + _groupCount[2], _count));
            m.SetVector(SplatShaderIds._SplatGroupShBase, new Vector4(_groupShBase[0] & 4095, _groupShBase[1] & 4095, _groupShBase[2] & 4095, _groupShBase[3] & 4095));
            m.SetVector(SplatShaderIds._SplatGroupShBaseHi, new Vector4(_groupShBase[0] >> 12, _groupShBase[1] >> 12, _groupShBase[2] >> 12, _groupShBase[3] >> 12));
            m.SetVector(s_camDataId, key);
            if (degree == 1) m.EnableKeyword("MOHOLO_SH1"); else m.DisableKeyword("MOHOLO_SH1");
            if (degree == 2) m.EnableKeyword("MOHOLO_SH2"); else m.DisableKeyword("MOHOLO_SH2");
            if (degree == 3) m.EnableKeyword("MOHOLO_SH3"); else m.DisableKeyword("MOHOLO_SH3");
            if (_shColorCommands == null) _shColorCommands = new CommandBuffer { name = "Moholo Universal Splatting SH colour" };
            CommandBuffer cmd = _shColorCommands;
            cmd.Clear();
            cmd.SetRenderTarget(st.ShColor);
            cmd.DrawProcedural(Matrix4x4.identity, m, 0, MeshTopology.Triangles, 3);
            Graphics.ExecuteCommandBuffer(cmd);
            st.ShColorKey = key; st.ShColorVersion = _dataVersion;
            return true;
        }

        static RenderTexture NewPackedTarget(int w, int h, string name)
        {
            var t = new RenderTexture(w, h, GraphicsFormat.R32G32B32A32_UInt, GraphicsFormat.None)
            { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, autoGenerateMips = false, hideFlags = HideFlags.HideAndDontSave };
            if (!t.Create()) { Release(t); throw new InvalidOperationException("the packed splat textures (" + w + " x " + h + " RGBA32UI) could not be created"); }
            return t;
        }

        void ReleasePacked()
        {
            if (_packedA != null) { _packedA.Release(); Release(_packedA); _packedA = null; }
            if (_packedB != null) { _packedB.Release(); Release(_packedB); _packedB = null; }
        }

        /// <summary>Writes the packed layout from the four upload textures (one fragment per gaussian); frees them unless they are kept for another upload.</summary>
        void PackOnGpu(int w, int h, bool keep)
        {
            if (_packedA == null || _packedA.width != w || _packedA.height != h || !_packedA.IsCreated() || !_packedB.IsCreated())
            {
                ReleasePacked();
                _packedA = NewPackedTarget(w, h, "Splat Packed A");
                _packedB = NewPackedTarget(w, h, "Splat Packed B");
            }
            _packedW = w; _packedH = h;
            if (_packMaterial == null)
            {
                if (s_packShader == null) s_packShader = Resources.Load<Shader>("MoholoSplatPack");
                if (s_packShader == null) throw new InvalidOperationException("shader 'Hidden/Moholo/SplatPack' is missing");
                _packMaterial = new Material(s_packShader) { name = "Moholo Splat Pack", hideFlags = HideFlags.HideAndDontSave };
            }
            _packMaterial.SetTexture(SplatShaderIds._SplatPositions, _positions);
            _packMaterial.SetTexture(SplatShaderIds._SplatScales, _scales);
            _packMaterial.SetTexture(SplatShaderIds._SplatRotations, _rotations);
            _packMaterial.SetTexture(SplatShaderIds._SplatColors, _colors);
            using (var cmd = new CommandBuffer { name = "Moholo Universal Splatting pack" })
            {
                cmd.SetRenderTarget(new RenderTargetIdentifier[] { _packedA, _packedB }, _packedA.depthBuffer);
                cmd.DrawProcedural(Matrix4x4.identity, _packMaterial, 0, MeshTopology.Triangles, 3);
                Graphics.ExecuteCommandBuffer(cmd);
            }
            if (!keep && !PackedDebug)
            {
                // the GPU runs the pass before it frees the textures it reads
                Release(_positions); Release(_scales); Release(_rotations); Release(_colors);
                _positions = _scales = _rotations = _colors = null;
            }
        }
    }
}
