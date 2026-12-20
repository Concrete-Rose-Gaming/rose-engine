// Models: base colour texture times vertex colour, then the same toon light and haze as meshes (mesh.frag.hlsl).
// Binding rules: fragment samplers are t#/s# in space2, uniforms b# in space3.

Texture2D<float4> BaseColor : register(t0, space2);
SamplerState BaseSampler : register(s0, space2);

cbuffer Lighting : register(b0, space3) // the same data the mesh pass pushes
{
    float4 ToLight;
    float4 ShadowTint;
    float4 MiddleTint;
    float4 HazeColor;
    float4 EyeAndHaze;
    float4 HazeRange;
};

cbuffer Material : register(b1, space3)
{
    float4 MaterialParams; // x: alpha cutoff (0 = opaque)
};

struct PSInput
{
    float3 Normal : TEXCOORD0;
    float4 Color : TEXCOORD1;
    float4 WorldAndUnlit : TEXCOORD2;
    float2 Uv : TEXCOORD3;
    bool Front : SV_IsFrontFace;
};

float4 main(PSInput input) : SV_Target0
{
    float4 texel = BaseColor.Sample(BaseSampler, input.Uv);
    if (texel.a < MaterialParams.x) discard;

    float3 n = normalize(input.Normal);
    if (!input.Front) n = -n; // double-sided surfaces: the back is lit as its own front
    float light = dot(n, ToLight.xyz);
    float w = max(fwidth(light), 1e-4);
    float3 tint = lerp(ShadowTint.rgb, MiddleTint.rgb, smoothstep(0.05 - w, 0.05 + w, light));
    tint = lerp(tint, float3(1, 1, 1), smoothstep(0.55 - w, 0.55 + w, light));
    float3 color = texel.rgb * input.Color.rgb * lerp(tint, float3(1, 1, 1), input.WorldAndUnlit.w);

    float distance = length(input.WorldAndUnlit.xyz - EyeAndHaze.xyz);
    float haze = saturate((distance - EyeAndHaze.w) * HazeRange.x);
    return float4(lerp(color, HazeColor.rgb, haze * haze), 1.0);
}
