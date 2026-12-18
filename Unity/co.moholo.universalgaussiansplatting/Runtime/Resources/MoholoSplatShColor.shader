// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// Colour pre-pass of the packed vertex-stage draw for scenes with SH bands: one fragment per gaussian (a target of the
// data textures' size, texel i = gaussian i) evaluates its SH colour for the camera position, so the four corners of its
// quad read one texel instead of evaluating the bands four times. The idea of colouring every gaussian once per view
// before the draw follows PlayCanvas (MIT), which bakes SH into its work buffer when the camera has turned far enough;
// here it runs for every new camera position, so the picture is the one per-vertex evaluation gives (to half precision).
Shader "Hidden/Moholo/SplatShColor"
{
    SubShader
    {
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off
            Blend Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_local MOHOLO_SH1 MOHOLO_SH2 MOHOLO_SH3
            #include "UnityCG.cginc"

            Texture2D<uint4> _SplatPositions; // packed A
            Texture2D<uint4> _SplatColors;    // packed B
            Texture2D<float4> _SplatSh;
            float4 _SplatLayout;   // x = data width, z = SH width, w = gaussians
            float4 _SplatGroupEnd;
            float4 _SplatGroupShBase;
            float4 _SplatGroupShBaseHi;
            float4 _SplatCamData;  // xyz = camera position in the data's own space, w = 1 when output must be linear

            #include "MoholoSplatSh.cginc"

            float4 vert(uint vid : SV_VertexID) : SV_POSITION
            {
                // one triangle over the whole target
                float2 p = float2((vid & 1u) != 0u ? 3.0 : -1.0, (vid & 2u) != 0u ? 3.0 : -1.0);
                return float4(p, 0.5, 1.0);
            }

            float4 frag(float4 pos : SV_POSITION) : SV_Target
            {
                uint2 t = uint2(pos.xy);
                uint index = t.y * (uint)_SplatLayout.x + t.x;
                if ((float)index >= _SplatLayout.w) return 0.0;
                int3 tc = int3(t, 0);
                uint4 A = _SplatPositions.Load(tc);
                uint4 B = _SplatColors.Load(tc);
                float3 dc = float3(f16tof32(B.y), f16tof32(B.y >> 16), f16tof32(B.z));
                float3 rgb = EvalSh(index, dc, normalize(asfloat(A.xyz) - _SplatCamData.xyz));
                if (_SplatCamData.w > 0.5) rgb = GammaToLinearSpace(rgb);
                return float4(rgb, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
