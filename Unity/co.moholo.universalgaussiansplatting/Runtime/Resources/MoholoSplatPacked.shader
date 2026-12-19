// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// Gaussian splat pass for devices without compute shaders, on packed data: every value a vertex needs comes from two
// integer texels (32 bytes per gaussian) instead of four float texels (40 bytes), so each quad corner makes three
// fetches (order + two) instead of five. The layout (see UniversalGaussianRenderer.Packed.cs):
//   A = (x, y, z as float bits, scale x | scale y << 16 as halves)
//   B = (scale z | opacity << 16, r | g << 16, b | qc << 16, qa | qb << 15 | largest << 30)
// where r g b are the SH degree-0 coefficients as halves and the rotation is stored as its three smallest components
// (15 bits each, the largest one follows from the unit length) and the index of the largest.
// The image is the one MoholoSplat.shader draws: the same projection, footprint, cut-off and SH evaluation; the
// footprint is computed as (J W R S)(J W R S)^T, which is J W R S S^T R^T W^T J^T rearranged, without forming the 3D
// covariance. The rotation is quantised more finely than the half floats of the unpacked layout.
Shader "Hidden/Moholo/SplatPacked"
{
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Splat"
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend One OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma multi_compile_local __ MOHOLO_SH1 MOHOLO_SH2 MOHOLO_SH3
            #pragma multi_compile_local __ MOHOLO_INDEXED MOHOLO_TRIANGLE
            #pragma multi_compile_local __ MOHOLO_SHCOLOR
            #pragma multi_compile_local __ MOHOLO_PACKED_DEBUG
            #pragma multi_compile_local __ MOHOLO_TRANSPARENCY
            #include "UnityCG.cginc"
            #include "MoholoSplatTransparency.cginc"

            Texture2D<uint4> _SplatPositions; // packed A (the renderer binds it under the unpacked layout's names)
            Texture2D<uint4> _SplatColors;    // packed B
            Texture2D<float4> _SplatSh;
            Texture2D<float4> _SplatOrder;
            #if defined(MOHOLO_PACKED_DEBUG)
            // diagnostics: the upload textures, kept; _SplatDebug 6 / 7 / 8 / 9 takes the rotation / scale / position / colour and opacity from them
            Texture2D<float4> _SplatPosU, _SplatScaleU, _SplatRotU, _SplatColU;
            #endif
            Texture2D<float4> _SplatShColor; // MOHOLO_SHCOLOR: this frame's colour of every gaussian (MoholoSplatShColor.shader)

            float4x4 _SplatToWorld;
            float4x4 _WorldToSplat;
            float4 _SplatLayout;   // x = data width, y = order width, z = SH width
            float4 _SplatGroupEnd;
            float4 _SplatGroupShBase;
            float4 _SplatGroupShBaseHi;
            float4 _SplatParams;   // x = scale multiplier, y = opacity multiplier, z = 1 when output must be linear, w = low-pass (px^2)
            float _SplatCutoff;
            float _SplatMaxExtent;
            float4 _SplatReveal;
            float4 _SplatRevealB;
            float RevealAt(float3 center)
            {
                if (_SplatRevealB.w < 0.5) return 1.0;
                float a = saturate((_SplatReveal.w - distance(center, _SplatReveal.xyz)) * _SplatRevealB.x);
                return a * a * (3.0 - 2.0 * a) * _SplatRevealB.z;
            }
            float _SplatAntialias;
            float _SplatDiscard;   // 1 = discard fragments below the cut-off instead of blending zero (same picture)
            float _SplatDebug;     // 0 = normal, 3 = collapse every quad after the order fetch, 4 = full vertex work but collapse

            struct appdata
            {
                uint vid : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 col : COLOR0;
                float2 uv : TEXCOORD0;
                #if defined(MOHOLO_TRANSPARENCY)
                float4 screen : TEXCOORD1;
                #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };

            #include "MoholoSplatSh.cginc"
            #include "MoholoSplatMask.cginc"

            float2 SplatCorner(uint vid, out uint slot)
            {
            #if defined(MOHOLO_TRIANGLE)
                // one triangle around the unit circle of the footprint: the equilateral triangle with that incircle
                slot = vid / 3u;
                uint corner = vid - slot * 3u;
                return corner == 0u ? float2(0.0, 2.0) : float2(corner == 1u ? -1.7320508 : 1.7320508, -1.0);
            #elif defined(MOHOLO_INDEXED)
                slot = vid >> 2;
                return float2((vid & 1u) != 0u ? 1.0 : -1.0, (vid & 2u) != 0u ? 1.0 : -1.0);
            #else
                slot = vid / 6u;
                uint corner = vid - slot * 6u;
                return float2((corner == 1u || corner >= 4u) ? 1.0 : -1.0, (corner == 2u || corner == 3u || corner == 5u) ? 1.0 : -1.0);
            #endif
            }

            #include "MoholoSplatRotation.cginc"

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // everything that is culled collapses to a point outside the clip volume
                o.pos = float4(0.0, 0.0, 2.0, 1.0);

                uint slot;
                float2 corner = SplatCorner(v.vid, slot);
                uint ow = (uint)_SplatLayout.y;
                uint index = (uint)(_SplatOrder.Load(int3(slot % ow, slot / ow, 0)).r + 0.5);
                if (_SplatDebug > 2.5 && _SplatDebug < 3.5) return o;
                uint dw = (uint)_SplatLayout.x;
                int3 tc = int3(index % dw, index / dw, 0);
                uint4 A = _SplatPositions.Load(tc);
                uint4 B = _SplatColors.Load(tc);

                float3 center = asfloat(A.xyz);
            #if defined(MOHOLO_PACKED_DEBUG)
                if (_SplatDebug > 7.5 && _SplatDebug < 8.5) center = _SplatPosU.Load(tc).xyz;
            #endif
                float reveal = RevealAt(center);
                float mask = MaskAt(center);
                float opacity = saturate(f16tof32(B.x >> 16) * _SplatParams.y) * reveal * mask;
            #if defined(MOHOLO_PACKED_DEBUG)
                if (_SplatDebug > 8.5 && _SplatDebug < 9.5) opacity = saturate(_SplatColU.Load(tc).a * _SplatParams.y) * reveal * mask;
            #endif
                if (opacity < _SplatCutoff) return o;

                float3 world = mul(_SplatToWorld, float4(center, 1.0)).xyz;
                float3 view = mul(UNITY_MATRIX_V, float4(world, 1.0)).xyz;
                float4 clip = mul(UNITY_MATRIX_P, float4(view, 1.0));
                if (clip.w <= 0.0) return o;
                float depth = -view.z;
                float3 ndc = clip.xyz / clip.w;
                if (depth < _ProjectionParams.y) return o;

                float3 s = float3(f16tof32(A.w), f16tof32(A.w >> 16), f16tof32(B.x)) * (_SplatParams.x * (reveal >= 1.0 ? 1.0 : lerp(_SplatRevealB.y, 1.0, reveal)));
                float4 q = UnpackRotation(B.z >> 16, B.w);
            #if defined(MOHOLO_PACKED_DEBUG)
                if (_SplatDebug > 5.5 && _SplatDebug < 6.5) q = _SplatRotU.Load(tc);
                if (_SplatDebug > 9.5 && _SplatDebug < 10.5) { uint qc2; uint w2 = PackRotation(_SplatRotU.Load(tc), qc2); q = UnpackRotation(qc2, w2); }
                if (_SplatDebug > 10.5 && _SplatDebug < 11.5) { uint qc2; uint w2 = PackRotation(_SplatRotU.Load(tc), qc2); q = UnpackRotation(qc2, B.w); }
                if (_SplatDebug > 11.5 && _SplatDebug < 12.5) { uint qc2; uint w2 = PackRotation(_SplatRotU.Load(tc), qc2); q = UnpackRotation(B.z >> 16, w2); }
                if (_SplatDebug > 6.5 && _SplatDebug < 7.5) s = _SplatScaleU.Load(tc).xyz * _SplatParams.x;
            #endif
                float x = q.x, y = q.y, z = q.z, w = q.w;
                float3x3 R = float3x3(
                    1.0 - 2.0 * (y * y + z * z), 2.0 * (x * y - w * z), 2.0 * (x * z + w * y),
                    2.0 * (x * y + w * z), 1.0 - 2.0 * (x * x + z * z), 2.0 * (y * z - w * x),
                    2.0 * (x * z - w * y), 2.0 * (y * z + w * x), 1.0 - 2.0 * (x * x + y * y));
                float3x3 RS = float3x3(R[0] * s, R[1] * s, R[2] * s); // R * diag(s)
                float3x3 toView = mul((float3x3)UNITY_MATRIX_V, (float3x3)_SplatToWorld);

                float p00 = UNITY_MATRIX_P[0][0], p11 = UNITY_MATRIX_P[1][1];
                float2 focal = float2(p00, p11) * 0.5 * _ScreenParams.xy;
                float2 lim = 1.3 / abs(float2(p00, p11));
                float2 txy = clamp(view.xy / depth, -lim, lim) * depth;
                float invD = 1.0 / depth;
                float3 j0 = float3(focal.x * invD, 0.0, focal.x * txy.x * invD * invD);
                float3 j1 = float3(0.0, focal.y * invD, focal.y * txy.y * invD * invD);
                if (UNITY_MATRIX_P[3][3] > 0.5)
                {
                    j0 = float3(focal.x, 0.0, 0.0);
                    j1 = float3(0.0, focal.y, 0.0);
                }
                // rows of J W R S: the footprint's covariance is u0 u0, u0 u1, u1 u1
                float3 u0 = mul(mul(j0, toView), RS);
                float3 u1 = mul(mul(j1, toView), RS);
                float a0 = dot(u0, u0);
                float b = dot(u0, u1);
                float c0 = dot(u1, u1);
                float a = a0 + _SplatParams.w;
                float c = c0 + _SplatParams.w;
                if (_SplatAntialias > 0.5)
                {
                    opacity *= sqrt(max(a0 * c0 - b * b, 0.0) / max(a * c - b * b, 1e-20));
                    if (opacity < _SplatCutoff) return o;
                }

                float mid = 0.5 * (a + c);
                float rad = length(float2(0.5 * (a - c), b));
                float l1 = mid + rad;
                float l2 = max(mid - rad, 0.1);
                float2 d1 = float2(b, l1 - a);
                float d1len = length(d1);
                float2 axis1 = d1len > 1e-12 ? d1 / d1len : float2(1.0, 0.0);
                float2 axis2 = float2(-axis1.y, axis1.x);

                float extent = min(sqrt(2.0 * log(opacity / _SplatCutoff)), _SplatMaxExtent);
                float2 r1 = axis1 * min(sqrt(l1), 2048.0);
                float2 r2 = axis2 * min(sqrt(l2), 2048.0);
                float2 reach = extent * min(sqrt(l1), 2048.0) * 2.0 / _ScreenParams.xy;
                if (abs(ndc.x) > 1.0 + reach.x || abs(ndc.y) > 1.0 + reach.y) return o;

                float2 quad = corner * extent;
                float2 px = quad.x * r1 + quad.y * r2;
                o.pos = float4(clip.xy + px * 2.0 / _ScreenParams.xy * clip.w, clip.zw);
                #if defined(MOHOLO_TRANSPARENCY)
                o.screen = SplatScreen(o.pos, depth, unity_StereoEyeIndex);
                #endif
                o.uv = quad;

            #if defined(MOHOLO_SHCOLOR)
                // evaluated once per gaussian for this camera position by the colour pre-pass (output space included)
                float3 rgb = _SplatShColor.Load(tc).rgb;
            #else
                float3 dc = float3(f16tof32(B.y), f16tof32(B.y >> 16), f16tof32(B.z));
            #if defined(MOHOLO_PACKED_DEBUG)
                if (_SplatDebug > 8.5 && _SplatDebug < 9.5) dc = _SplatColU.Load(tc).rgb;
            #endif
                float3 camObj = mul(_WorldToSplat, float4(_WorldSpaceCameraPos, 1.0)).xyz;
                float3 rgb = EvalSh(index, dc, normalize(center - camObj));
                if (_SplatParams.z > 0.5) rgb = GammaToLinearSpace(rgb);
            #endif
                o.col = float4(rgb, opacity);
                if (_SplatDebug > 3.5 && _SplatDebug < 4.5) o.pos = float4((o.pos.x + rgb.r + opacity) * 1e-30, 0.0, 2.0, 1.0);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                #if defined(MOHOLO_TRANSPARENCY)
                SelectSplatBand(i.screen);
                #endif
                float alpha = min(0.99, i.col.a * exp(-0.5 * dot(i.uv, i.uv)));
                if (_SplatDiscard > 0.5 && alpha < _SplatCutoff) discard;
                alpha = alpha < _SplatCutoff ? 0.0 : alpha;
                return half4(i.col.rgb * alpha, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
