// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
Shader "Test/Panel" {
 Properties { _Color("Color",Color) = (1,1,1,1) }
 SubShader {
 Tags { "Queue"="Transparent" "RenderType"="Transparent" }
 Pass {
  Blend SrcAlpha OneMinusSrcAlpha
  ZWrite Off
  Cull Off
  CGPROGRAM
  #pragma vertex vert
  #pragma fragment frag
  #include "UnityCG.cginc"
  float4 _Color;
  float4 vert(float4 pos:POSITION):SV_POSITION {return UnityObjectToClipPos(pos);}
  float4 frag():SV_Target { return _Color; }
  ENDCG
 }
 }
}
