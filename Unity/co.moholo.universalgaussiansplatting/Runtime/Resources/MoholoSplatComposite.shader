// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// Puts the off-screen splat layer (premultiplied colour and coverage) over the camera target.
Shader "Hidden/Moholo/SplatComposite"
{
    Properties { _MainTex ("Splat layer", 2D) = "black" {} }
    SubShader
    {
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off
            Blend One OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            half4 frag(v2f_img i) : SV_Target { return tex2D(_MainTex, i.uv); }
            ENDCG
        }
    }
    Fallback Off
}
