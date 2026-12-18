// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// Builds the packed layout of the vertex-stage draw (MoholoSplatPacked.shader documents it) from the four uploaded
// textures, once per upload: one fragment per gaussian writes its two RGBA32UI texels. Running on the GPU keeps the
// upload path of every format unchanged (and some engines cannot upload integer textures from the CPU at all).
Shader "Hidden/Moholo/SplatPack"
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
            #include "UnityCG.cginc"

            Texture2D<float4> _SplatPositions;
            Texture2D<float4> _SplatScales;
            Texture2D<float4> _SplatRotations;
            Texture2D<float4> _SplatColors;

            float4 vert(uint vid : SV_VertexID) : SV_POSITION
            {
                float2 p = float2((vid & 1u) != 0u ? 3.0 : -1.0, (vid & 2u) != 0u ? 3.0 : -1.0);
                return float4(p, 0.5, 1.0);
            }

            #include "MoholoSplatRotation.cginc"

            struct Packed { uint4 a : SV_Target0; uint4 b : SV_Target1; };

            Packed frag(float4 pos : SV_POSITION)
            {
                int3 tc = int3(uint2(pos.xy), 0);
                float4 p = _SplatPositions.Load(tc);
                float4 s = _SplatScales.Load(tc);
                float4 q = _SplatRotations.Load(tc);
                float4 c = _SplatColors.Load(tc);
                uint qc; uint rot = PackRotation(q, qc);
                Packed o;
                o.a = uint4(asuint(p.xyz), f32tof16(s.x) | (f32tof16(s.y) << 16));
                o.b = uint4(f32tof16(s.z) | (f32tof16(c.a) << 16), f32tof16(c.r) | (f32tof16(c.g) << 16),
                            f32tof16(c.b) | (qc << 16), rot);
                return o;
            }
            ENDCG
        }
    }
    Fallback Off
}
