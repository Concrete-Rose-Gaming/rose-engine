// Billboards have the colours of their picture whatever the light is, and fade into the haze with everything else.
// Binding rules: fragment samplers are t#/s# in space2, uniforms b# in space3.
Texture2D<float4> Picture : register(t0, space2);
SamplerState PictureSampler : register(s0, space2);

cbuffer Lighting : register(b0, space3) // the start of the block in lighting.hlsli
{
    float4 ToLight;
    float4 ShadowTint;
    float4 MiddleTint;
    float4 HazeColor;    // as the screen shows it
    float4 EyeAndHaze;   // xyz: camera position, w: haze start distance
    float4 HazeRange;    // x: 1 / (end - start) or 0
};

struct PSInput
{
    float2 Uv : TEXCOORD0;
    float4 Color : TEXCOORD1;
    float3 World : TEXCOORD2;
};

float4 main(PSInput input) : SV_Target0
{
    float4 color = Picture.Sample(PictureSampler, input.Uv) * input.Color;
    float haze = saturate((length(input.World - EyeAndHaze.xyz) - EyeAndHaze.w) * HazeRange.x);
    // What only adds light has no alpha, so it goes out in the haze.
    color.rgb = lerp(color.rgb, HazeColor.rgb * color.a, haze * haze);
    return color;
}
