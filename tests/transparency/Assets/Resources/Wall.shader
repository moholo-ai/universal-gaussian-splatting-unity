// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
Shader "Test/Wall" {
 Properties { _Color("Color",Color) = (1,1,1,1) }
 SubShader {
 Tags { "Queue"="Geometry" "RenderType"="Opaque" }
 Pass {
  Blend Off
  ZWrite On
  Cull Off
  CGPROGRAM
  #pragma vertex vert
  #pragma fragment frag
  #include "UnityCG.cginc"
  float4 _Color;
  float4 vert(float4 pos:POSITION):SV_POSITION {return UnityObjectToClipPos(pos);}
  float4 frag():SV_Target { return float4(0.75,0.64,0.13,1); }
  ENDCG
 }
 }
}
