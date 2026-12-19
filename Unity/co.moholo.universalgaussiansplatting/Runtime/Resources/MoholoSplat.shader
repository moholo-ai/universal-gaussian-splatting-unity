// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// Gaussian splat pass. One quad (two triangles, six vertices) per gaussian, addressed by
// SV_VertexID so the same program runs with and without instancing, compute or structured
// buffers. All per-gaussian data is fetched from textures with integer loads.
Shader "Hidden/Moholo/Splat"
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
            #pragma multi_compile_local __ MOHOLO_INDEXED
            #pragma multi_compile_local __ MOHOLO_TRANSPARENCY
            #include "UnityCG.cginc"
            #include "MoholoSplatTransparency.cginc"

            Texture2D<float4> _SplatPositions;
            Texture2D<float4> _SplatScales;
            Texture2D<float4> _SplatRotations;
            Texture2D<float4> _SplatColors;
            Texture2D<float4> _SplatSh;
            Texture2D<float4> _SplatOrder;

            float4x4 _SplatToWorld;
            float4x4 _WorldToSplat;
            float4 _SplatLayout;   // x = data width, y = order width, z = SH width (SH texels per gaussian follow from its degree group)
            float4 _SplatGroupEnd;     // gaussians are packed in SH degree groups 0, 1, 2, 3: xyz = index where groups 0, 1, 2 end
            float4 _SplatGroupShBase;  // first SH texel of each group, low 12 bits (a float holds integers exactly only up to 2^24)
            float4 _SplatGroupShBaseHi; // and the bits above
            float4 _SplatParams;   // x = scale multiplier, y = opacity multiplier, z = 1 when output must be linear, w = low-pass (px^2)
            float _SplatCutoff;    // opacity under which nothing is drawn (1/255 = exact)
            float _SplatMaxExtent; // largest quad half-size in standard deviations (3.4 = exact at the cut-off; less = faster, changes the image)
            // load-in effect (see MoholoSplatView.compute, which computes the same)
            #include "MoholoSplatMask.cginc"
            float4 _SplatReveal;   // xyz = centre in the data's own space, w = radius
            float4 _SplatRevealB;  // x = 1 / width of the soft edge, y = scale at the edge, z = fade of everything, w = 1 when on
            float RevealAt(float3 center)
            {
                if (_SplatRevealB.w < 0.5) return 1.0;
                float a = saturate((_SplatReveal.w - distance(center, _SplatReveal.xyz)) * _SplatRevealB.x);
                return a * a * (3.0 - 2.0 * a) * _SplatRevealB.z;
            }
            float _SplatAntialias; // 1 = scale opacity by the footprint ratio before / after the low-pass
            float _SplatDebug;     // diagnostics: 0 = normal, 1 = position only (fixed 3 px dots), 2 = no scale / rotation fetch, 3 = collapse every quad, 4 = full vertex work but collapse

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

            static const float SH_C0 = 0.28209479177387814;
            static const float SH_C1 = 0.4886025119029199;

            float3 ShFloat3(uint base, uint k)
            {
                // coefficient k (0-based above DC) = floats [3k, 3k+2] of this gaussian's run
                uint f0 = k * 3u;
                uint w = (uint)_SplatLayout.z;
                uint t0 = base + f0 / 4u;
                float4 a = _SplatSh.Load(int3(t0 % w, t0 / w, 0));
                uint c = f0 % 4u;
                if (c == 0u) return a.xyz;
                if (c == 1u) return a.yzw;
                uint t1 = t0 + 1u;
                float4 b = _SplatSh.Load(int3(t1 % w, t1 / w, 0));
                if (c == 2u) return float3(a.z, a.w, b.x);
                return float3(a.w, b.x, b.y);
            }

            float3 EvalSh(uint index, float3 dc, float3 dir)
            {
                float3 c = SH_C0 * dc;
            #if defined(MOHOLO_SH1) || defined(MOHOLO_SH2) || defined(MOHOLO_SH3)
                // this gaussian's own degree and where its coefficients start (a gaussian only reads the bands it has)
                float fi = (float)index;
                uint deg = fi < _SplatGroupEnd.x ? 0u : fi < _SplatGroupEnd.y ? 1u : fi < _SplatGroupEnd.z ? 2u : 3u;
                if (deg == 0u) return max(c + 0.5, 0.0);
                uint first = deg == 1u ? (uint)_SplatGroupEnd.x : deg == 2u ? (uint)_SplatGroupEnd.y : (uint)_SplatGroupEnd.z;
                uint tps = deg == 1u ? 3u : deg == 2u ? 6u : 12u;
                uint base = (uint)(deg == 1u ? _SplatGroupShBaseHi.y : deg == 2u ? _SplatGroupShBaseHi.z : _SplatGroupShBaseHi.w) * 4096u
                          + (uint)(deg == 1u ? _SplatGroupShBase.y : deg == 2u ? _SplatGroupShBase.z : _SplatGroupShBase.w) + (index - first) * tps;
                float x = dir.x, y = dir.y, z = dir.z;
                c += SH_C1 * (-y * ShFloat3(base, 0u) + z * ShFloat3(base, 1u) - x * ShFloat3(base, 2u));
            #if defined(MOHOLO_SH2) || defined(MOHOLO_SH3)
                if (deg < 2u) return max(c + 0.5, 0.0);
                float xx = x * x, yy = y * y, zz = z * z, xy = x * y, yz = y * z, xz = x * z;
                c += 1.0925484305920792 * xy * ShFloat3(base, 3u)
                   - 1.0925484305920792 * yz * ShFloat3(base, 4u)
                   + 0.31539156525252005 * (2.0 * zz - xx - yy) * ShFloat3(base, 5u)
                   - 1.0925484305920792 * xz * ShFloat3(base, 6u)
                   + 0.5462742152960396 * (xx - yy) * ShFloat3(base, 7u);
            #if defined(MOHOLO_SH3)
                if (deg < 3u) return max(c + 0.5, 0.0);
                c += -0.5900435899266435 * y * (3.0 * xx - yy) * ShFloat3(base, 8u)
                   + 2.890611442640554 * xy * z * ShFloat3(base, 9u)
                   - 0.4570457994644658 * y * (4.0 * zz - xx - yy) * ShFloat3(base, 10u)
                   + 0.3731763325901154 * z * (2.0 * zz - 3.0 * xx - 3.0 * yy) * ShFloat3(base, 11u)
                   - 0.4570457994644658 * x * (4.0 * zz - xx - yy) * ShFloat3(base, 12u)
                   + 1.445305721320277 * z * (xx - yy) * ShFloat3(base, 13u)
                   - 0.5900435899266435 * x * (xx - 3.0 * yy) * ShFloat3(base, 14u);
            #endif
            #endif
            #endif
                return max(c + 0.5, 0.0);
            }

            // Quad corner of a vertex. With the index buffer a gaussian has four vertices (the vertex stage runs four times, not six).
            float2 SplatCorner(uint vid, out uint slot)
            {
            #if defined(MOHOLO_INDEXED)
                slot = vid >> 2;
                return float2((vid & 1u) != 0u ? 1.0 : -1.0, (vid & 2u) != 0u ? 1.0 : -1.0);
            #else
                slot = vid / 6u;
                uint corner = vid - slot * 6u;
                return float2((corner == 1u || corner >= 4u) ? 1.0 : -1.0, (corner == 2u || corner == 3u || corner == 5u) ? 1.0 : -1.0);
            #endif
            }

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
                uint dw = (uint)_SplatLayout.x;
                int3 tc = int3(index % dw, index / dw, 0);

                if (_SplatDebug > 2.5) return o;
                if (_SplatDebug > 0.5 && _SplatDebug < 1.5)
                {
                    float4 c1 = mul(UNITY_MATRIX_VP, mul(_SplatToWorld, float4(_SplatPositions.Load(tc).xyz, 1.0)));
                    float2 q1 = corner;
                    o.pos = float4(c1.xy + q1 * 3.0 * _SplatParams.x / _ScreenParams.xy * c1.w, c1.zw);
                    o.uv = q1; o.col = float4(1.0, 1.0, 1.0, 0.05);
                    return o;
                }

                float4 colorOpacity = _SplatColors.Load(tc);
                float3 center = _SplatPositions.Load(tc).xyz;
                float reveal = RevealAt(center);
                float opacity = saturate(colorOpacity.a * _SplatParams.y) * reveal * MaskAt(center);
                if (opacity < _SplatCutoff) return o;

                float3 world = mul(_SplatToWorld, float4(center, 1.0)).xyz;
                float3 view = mul(UNITY_MATRIX_V, float4(world, 1.0)).xyz;
                float4 clip = mul(UNITY_MATRIX_P, float4(view, 1.0));
                if (clip.w <= 0.0) return o;
                float depth = -view.z; // distance in front of the camera
                float3 ndc = clip.xyz / clip.w;
                // behind the near plane. A centre outside the frustum is no reason to drop a gaussian: a large one still reaches
                // into the picture (the footprint test comes later, once its size is known).
                if (depth < _ProjectionParams.y) return o;

                float3 s = float3(0.01, 0.02, 0.005);
                float4 q = float4(0.0, 0.0, 0.0, 1.0);
                if (_SplatDebug < 1.5)
                {
                    s = _SplatScales.Load(tc).xyz * (_SplatParams.x * (reveal >= 1.0 ? 1.0 : lerp(_SplatRevealB.y, 1.0, reveal)));
                    q = _SplatRotations.Load(tc);
                }
                float x = q.x, y = q.y, z = q.z, w = q.w;
                float3x3 R = float3x3(
                    1.0 - 2.0 * (y * y + z * z), 2.0 * (x * y - w * z), 2.0 * (x * z + w * y),
                    2.0 * (x * y + w * z), 1.0 - 2.0 * (x * x + z * z), 2.0 * (y * z - w * x),
                    2.0 * (x * z - w * y), 2.0 * (y * z + w * x), 1.0 - 2.0 * (x * x + y * y));
                float3x3 RS = float3x3(R[0] * s, R[1] * s, R[2] * s); // R * diag(s)
                float3x3 toView = mul((float3x3)UNITY_MATRIX_V, (float3x3)_SplatToWorld);
                float3x3 T = mul(toView, RS);
                float3x3 cov = mul(T, transpose(T));

                // perspective Jacobian in pixels; clamp the off-axis terms so gaussians near the
                // frustum edge do not blow up
                float p00 = UNITY_MATRIX_P[0][0], p11 = UNITY_MATRIX_P[1][1];
                float2 focal = float2(p00, p11) * 0.5 * _ScreenParams.xy;
                float2 lim = 1.3 / abs(float2(p00, p11));
                float2 txy = clamp(view.xy / depth, -lim, lim) * depth;
                float invD = 1.0 / depth;
                float3 j0 = float3(focal.x * invD, 0.0, focal.x * txy.x * invD * invD);
                float3 j1 = float3(0.0, focal.y * invD, focal.y * txy.y * invD * invD);
                if (UNITY_MATRIX_P[3][3] > 0.5)
                {
                    // orthographic camera: size on screen does not depend on depth
                    j0 = float3(focal.x, 0.0, 0.0);
                    j1 = float3(0.0, focal.y, 0.0);
                }
                float3 cj0 = mul(cov, j0), cj1 = mul(cov, j1);
                float a0 = dot(j0, cj0);
                float b = dot(j0, cj1);
                float c0 = dot(j1, cj1);
                float a = a0 + _SplatParams.w;
                float c = c0 + _SplatParams.w;
                if (_SplatAntialias > 0.5)
                {
                    // the low-pass widens the footprint; keep the gaussian's integral by lowering its opacity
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

                // the quad ends where the gaussian drops under 1/255: r^2 = 2 ln(255 * opacity)
                float extent = min(sqrt(2.0 * log(opacity / _SplatCutoff)), _SplatMaxExtent);
                float2 r1 = axis1 * min(sqrt(l1), 2048.0);
                float2 r2 = axis2 * min(sqrt(l2), 2048.0);
                // frustum: reject when the whole quad is outside
                float2 reach = extent * min(sqrt(l1), 2048.0) * 2.0 / _ScreenParams.xy;
                if (abs(ndc.x) > 1.0 + reach.x || abs(ndc.y) > 1.0 + reach.y) return o;

                float2 quad = corner * extent;
                float2 px = quad.x * r1 + quad.y * r2;
                if (_SplatDebug > 4.5) px *= (5.0 - _SplatDebug); // diagnostics: real vertex work and positions, zero-area quads
                o.pos = float4(clip.xy + px * 2.0 / _ScreenParams.xy * clip.w, clip.zw);
                #if defined(MOHOLO_TRANSPARENCY)
                o.screen = SplatScreen(o.pos, depth, unity_StereoEyeIndex);
                #endif
                o.uv = quad;

                float3 camObj = mul(_WorldToSplat, float4(_WorldSpaceCameraPos, 1.0)).xyz;
                float3 rgb = EvalSh(index, colorOpacity.rgb, normalize(center - camObj));
                if (_SplatParams.z > 0.5) rgb = GammaToLinearSpace(rgb);
                o.col = float4(rgb, opacity);
                // diagnostics: full vertex work whose result still feeds the position, but nothing is rasterised
                if (_SplatDebug > 3.5 && _SplatDebug < 4.5) o.pos = float4((o.pos.x + rgb.r + opacity) * 1e-30, 0.0, 2.0, 1.0);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                #if defined(MOHOLO_TRANSPARENCY)
                SelectSplatBand(i.screen);
                #endif
                float alpha = min(0.99, i.col.a * exp(-0.5 * dot(i.uv, i.uv)));
                // Below the visibility threshold the fragment must contribute nothing. Writing zero through the
                // premultiplied blend is exactly that, and avoids discard, which is slow on tile-based GPUs.
                alpha = alpha < _SplatCutoff ? 0.0 : alpha;
                return half4(i.col.rgb * alpha, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
