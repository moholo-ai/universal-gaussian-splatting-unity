// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
// Depth only in a private target. The scene still draws its original material.
Shader "Hidden/Moholo/SplatSurface"
{
    SubShader
    {
        Pass
        {
            Cull Off
            ZTest LEqual
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            float4x4 _MoholoSurfaceVP;
            float4 _MoholoSurfaceZ;
            struct Surface { float4 pos : SV_POSITION; float depth : TEXCOORD0; };
            Surface vert(float4 position : POSITION)
            {
                float4 world = mul(unity_ObjectToWorld, position);
                Surface o;
                o.pos = mul(_MoholoSurfaceVP, world);
                o.depth = dot(world, _MoholoSurfaceZ);
                return o;
            }
            float frag(Surface i) : SV_Target { return i.depth; }
            ENDCG
        }
    }
    Fallback Off
}
