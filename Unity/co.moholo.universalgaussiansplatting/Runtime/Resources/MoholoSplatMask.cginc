// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// Masks: shapes in space that keep or remove the gaussians inside them, with a soft edge. One function, MaskAt, used by
// every stage that decides whether a gaussian is drawn (the vertex stages and the view pass), before any other work on
// the gaussian. The C# mirror is SplatMaskSet.Weight; the uniforms are filled by SplatMaskSet.Apply.
//
// A mask is a unit shape seen through a matrix (data space -> the mask's own space):
//   0 box        |x|, |y|, |z| <= 0.5
//   1 ellipsoid  |p| <= 0.5
//   2 cylinder   axis y: |xz| <= 0.5, |y| <= 0.5
//   3 convex     the planes [first, first + count): inside where dot(n, p) + d >= 0 for all of them
// depth = distance inside the surface in the mask's space (0 on it, 0.5 at the centre of a unit shape); the weight rises
// from 0 on the surface to 1 at depth = feather. Returns 1 when no mask is set, so the picture is then exactly what it
// is without this code.
#ifndef MOHOLO_SPLAT_MASK_INCLUDED
#define MOHOLO_SPLAT_MASK_INCLUDED
#define MOHOLO_MASKS 4
#define MOHOLO_MASK_PLANES 24
float4 _SplatMaskInfo;                       // x = masks in use (0 = off)
float4x4 _SplatMaskM[MOHOLO_MASKS];          // data space -> mask space
float4 _SplatMaskA[MOHOLO_MASKS];            // x = shape, y = 1 / feather depth (0 = hard edge), z = 1: remove inside (else keep inside), w = first plane
float4 _SplatMaskB[MOHOLO_MASKS];            // x = planes
float4 _SplatMaskPlanes[MOHOLO_MASK_PLANES]; // xyz = unit normal pointing inside, w = offset

float MaskAt(float3 center)
{
    float w = 1.0;
    if (_SplatMaskInfo.x > 0.5)
    {
        for (int m = 0; m < MOHOLO_MASKS; m++)
        {
            if (m + 0.5 < _SplatMaskInfo.x)
            {
                float3 p = mul(_SplatMaskM[m], float4(center, 1.0)).xyz;
                float4 a = _SplatMaskA[m];
                float3 q = abs(p);
                float depth = 0.5 - max(q.x, max(q.y, q.z));                                // box
                if (a.x > 0.5) depth = 0.5 - length(p);                                     // ellipsoid
                if (a.x > 1.5) depth = min(0.5 - length(p.xz), 0.5 - q.y);                  // cylinder
                if (a.x > 2.5)                                                              // convex
                {
                    depth = 1e30;
                    int first = (int)(a.w + 0.5), n = (int)(_SplatMaskB[m].x + 0.5);
                    for (int k = 0; k < MOHOLO_MASK_PLANES; k++)
                    {
                        if (k < n)
                        {
                            float4 pl = _SplatMaskPlanes[min(first + k, MOHOLO_MASK_PLANES - 1)];
                            depth = min(depth, dot(pl.xyz, p) + pl.w);
                        }
                    }
                }
                float inside = a.y > 0.0 ? saturate(depth * a.y) : (depth >= 0.0 ? 1.0 : 0.0);
                inside = inside * inside * (3.0 - 2.0 * inside);
                w *= a.z > 0.5 ? 1.0 - inside : inside;
            }
        }
    }
    return w;
}
#endif
