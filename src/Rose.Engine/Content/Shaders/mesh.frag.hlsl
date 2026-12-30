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
    // What alpha says: see HazeRange.
    if (ToLight.w < 0.5) return float4(Toon(input.Color.rgb, n, input.WorldAndUnlit.xyz, input.WorldAndUnlit.w), 1.0 - HazeRange.z);
    float shine, bright;
    float3 color = Realistic(ToLinear(input.Color.rgb), n, input.WorldAndUnlit.xyz, input.Surface.x, input.Surface.y, 1.0, 0, input.WorldAndUnlit.w, shine, bright);
    return float4(color, HazeRange.z > 0.5 ? bright : 1.0);
}
