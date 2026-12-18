// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
//
// The rotation of the packed layout (MoholoSplatPacked.shader): a unit quaternion (x, y, z, w) as its three smallest
// components, 15 bits each, and the index of the largest (whose sign is made positive).
#ifndef MOHOLO_SPLAT_ROTATION_INCLUDED
#define MOHOLO_SPLAT_ROTATION_INCLUDED
uint Quantise15(float v)
{
    // [-1/sqrt 2, 1/sqrt 2] -> [0, 32767]
    return (uint)clamp((v * 1.41421356 + 1.0) * 0.5 * 32767.0 + 0.5, 0.0, 32767.0);
}

// the word qa | qb << 15 | largest << 30, and qc (15 bits) for the other word
uint PackRotation(float4 q, out uint qc)
{
    float n = dot(q, q);
    if (!(n > 1e-30)) { q = float4(0.0, 0.0, 0.0, 1.0); n = 1.0; }
    float4 aq = abs(q);
    uint largest = 3u; float big = aq.w, sgn = q.w;
    if (aq.x > big) { largest = 0u; big = aq.x; sgn = q.x; }
    if (aq.y > big) { largest = 1u; big = aq.y; sgn = q.y; }
    if (aq.z > big) { largest = 2u; big = aq.z; sgn = q.z; }
    // no vector ?: here: the browser's Direct3D translation got it wrong (RTX 4090, Chrome, ANGLE D3D11)
    float k = rsqrt(n);
    if (sgn < 0.0) k = -k;
    q *= k;
    float3 r = q.xyz;
    if (largest == 0u) r = q.yzw;
    else if (largest == 1u) r = q.xzw;
    else if (largest == 2u) r = q.xyw;
    qc = Quantise15(r.z);
    return Quantise15(r.x) | (Quantise15(r.y) << 15) | (largest << 30);
}

// unit quaternion (x, y, z, w) from the word and qc
float4 UnpackRotation(uint lo16, uint w)
{
    float3 abc = (float3(w & 0x7FFFu, (w >> 15) & 0x7FFFu, lo16 & 0x7FFFu) * (2.0 / 32767.0) - 1.0) * 0.70710678118654752;
    float d = sqrt(max(1.0 - dot(abc, abc), 0.0));
    // masked: the shift must not be taken as a signed one (bit 31 is set for the largest = z and w cases)
    uint largest = (w >> 30) & 3u;
    float4 q = float4(abc, d);
    if (largest == 0u) q = float4(d, abc);
    else if (largest == 1u) q = float4(abc.x, d, abc.yz);
    else if (largest == 2u) q = float4(abc.xy, d, abc.z);
    return q;
}
#endif
