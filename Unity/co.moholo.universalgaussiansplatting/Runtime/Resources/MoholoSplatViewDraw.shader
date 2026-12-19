// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// Splat pass for devices with compute shaders: everything per gaussian was computed by the view
// pass (MoholoSplatView.compute); a vertex only looks its gaussian up and places a quad corner.
Shader "Hidden/Moholo/SplatViewDraw"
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
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile_local __ MOHOLO_ORDER_TEXTURE
            #pragma multi_compile_local __ MOHOLO_INDEXED MOHOLO_TRIANGLE
            #pragma multi_compile_local __ MOHOLO_VIEW_PARTS
            #pragma multi_compile_local __ MOHOLO_TRANSPARENCY
            #include "UnityCG.cginc"
            #include "MoholoSplatTransparency.cginc"

            struct ViewSplat
            {
                float3 view;
                float extent;
                uint axes0, axes1, color0, color1;
            };

            StructuredBuffer<ViewSplat> _View;
        #if defined(MOHOLO_VIEW_PARTS)
            // records split over several buffers (GpuDepthSorter): record r is in part r >> _ViewPartBits
            StructuredBuffer<ViewSplat> _ViewPart1;
            StructuredBuffer<ViewSplat> _ViewPart2;
            StructuredBuffer<ViewSplat> _ViewPart3;
            uint _ViewPartBits;
            ViewSplat LoadView(uint index)
            {
                uint part = index >> _ViewPartBits, at = index & ((1u << _ViewPartBits) - 1u);
                ViewSplat s;
                [branch] if (part == 0u) s = _View[at];
                else if (part == 1u) s = _ViewPart1[at];
                else if (part == 2u) s = _ViewPart2[at];
                else s = _ViewPart3[at];
                return s;
            }
        #else
            ViewSplat LoadView(uint index) { return _View[index]; }
        #endif
            StructuredBuffer<uint> _Order;
            Texture2D<float4> _SplatOrder;   // the order as produced by the CPU sort
            float4 _SplatLayout;             // y = order texture width, x = gaussians (records per eye)
            float4 _SplatScreen;             // xy = the resolution the view pass computed pixel sizes for
            float _SplatCutoff;
            float _SplatDiscard;             // 1 = discard fragments below the cut-off instead of blending zero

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

            float2 Half2(uint v) { return float2(f16tof32(v & 0xFFFFu), f16tof32(v >> 16)); }

            // Quad corner of a vertex. With the index buffer a gaussian has four vertices (the vertex stage runs four times, not six).
            float2 SplatCorner(uint vid, out uint slot)
            {
            #if defined(MOHOLO_TRIANGLE)
                // one triangle around the unit circle of the footprint (beyond it the gaussian is below the cut-off): the
                // equilateral triangle with that incircle, 1.65 times the circle's area (the quad is 1.27 times, a triangle
                // around the whole quad 2.5 times)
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

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                uint slot;
                float2 quad = SplatCorner(v.vid, slot);
            #if defined(MOHOLO_ORDER_TEXTURE)
                uint ow = (uint)_SplatLayout.y;
                uint index = (uint)(_SplatOrder.Load(int3(slot % ow, slot / ow, 0)).r + 0.5);
            #else
                uint index = _Order[slot];
            #endif
                // stereo: each eye has its own records, one block after the other
                index += (uint)unity_StereoEyeIndex * (uint)_SplatLayout.x;
                ViewSplat s = LoadView(index);
                if (s.extent <= 0.0)
                {
                    // culled this frame: collapse outside the clip volume
                    o.pos = float4(2.0, 2.0, 2.0, 1.0); o.col = 0.0; o.uv = 0.0;
                    return o;
                }
                float4 clip = mul(UNITY_MATRIX_P, float4(s.view, 1.0));
                float2 px = quad.x * Half2(s.axes0) + quad.y * Half2(s.axes1);
                // the axes were computed for an upright projection; a flipped target mirrors them
                px.y *= UNITY_MATRIX_P[1][1] < 0.0 ? -1.0 : 1.0;
                o.pos = float4(clip.xy + px * 2.0 / _SplatScreen.xy * clip.w, clip.zw);
                #if defined(MOHOLO_TRANSPARENCY)
                o.screen = SplatScreen(o.pos, -s.view.z, unity_StereoEyeIndex);
                #endif
                o.uv = quad * s.extent;
                float2 rg = Half2(s.color0), ba = Half2(s.color1);
                o.col = float4(rg, ba);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                #if defined(MOHOLO_TRANSPARENCY)
                SelectSplatBand(i.screen);
                #endif
                float alpha = min(0.99, i.col.a * exp(-0.5 * dot(i.uv, i.uv)));
                // below the cut-off a fragment adds nothing: dropping it (when asked) saves the blend, the picture is the same
                if (_SplatDiscard > 0.5 && alpha < _SplatCutoff) discard;
                alpha = alpha < _SplatCutoff ? 0.0 : alpha;
                return half4(i.col.rgb * alpha, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
