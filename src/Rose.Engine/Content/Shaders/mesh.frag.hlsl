// Meshes built in code: vertex colours, lit in the frame's look (lighting.hlsli).
#include "lighting.hlsli"

struct PSInput
{
    float3 Normal : TEXCOORD0;
    float4 Color : TEXCOORD1;
    float4 WorldAndUnlit : TEXCOORD2;
    float2 Surface : TEXCOORD3; // x: roughness, y: metalness
};

float4 main(PSInput input) : SV_Target0
{
    float3 n = normalize(input.Normal);
    if (ToLight.w < 0.5) return float4(Toon(input.Color.rgb, n, input.WorldAndUnlit.xyz, input.WorldAndUnlit.w), 1.0);
    float shine;
    return float4(Realistic(ToLinear(input.Color.rgb), n, input.WorldAndUnlit.xyz, input.Surface.x, input.Surface.y, 1.0, 0, input.WorldAndUnlit.w, shine), 1.0);
}
