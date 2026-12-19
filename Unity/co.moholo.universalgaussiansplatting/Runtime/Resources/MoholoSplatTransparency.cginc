// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
#if defined(MOHOLO_TRANSPARENCY)
Texture2D<float> _SplatSurfaceDepth;
float4 _SplatTiles; // width, height, number of queues, number of eyes
float _SplatBand;

// Each quad has constant eye depth. Compute screen UV before viewport scaling,
// so a camera rect and separate stereo viewports address the same local tile.
float4 SplatScreen(float4 position, float depth, float eye)
{
    return float4(ComputeNonStereoScreenPos(position).xy / position.w, depth, eye);
}

void SelectSplatBand(float4 screen)
{
    int2 size = (int2)_SplatTiles.xy;
    int2 pixel = min((int2)(saturate(screen.xy) * size), size - 1);
    pixel.x += (int)screen.w * size.x;
    // A missing surface has zero depth. Draw after the last surface behind
    // this fragment, or before the first queue when none lies behind it.
    int band = 0;
    for (int k = 0; k < (int)_SplatTiles.z; ++k)
    {
        if (screen.z < _SplatSurfaceDepth.Load(int3(pixel, 0))) band = k + 1;
        pixel.x += size.x * (int)_SplatTiles.w;
    }
    if (band != _SplatBand) discard;
}
#endif
