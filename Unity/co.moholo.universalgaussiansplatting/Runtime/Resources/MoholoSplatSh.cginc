// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// SH evaluation of the packed vertex-stage draw and its colour pre-pass (the same code as MoholoSplat.shader's).
// Needs _SplatSh, _SplatLayout.z (SH texture width) and the degree-group uniforms declared before it is included.
#ifndef MOHOLO_SPLAT_SH_INCLUDED
#define MOHOLO_SPLAT_SH_INCLUDED
static const float SH_C0 = 0.28209479177387814;
static const float SH_C1 = 0.4886025119029199;

float3 ShFloat3(uint base, uint k)
{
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
#endif
