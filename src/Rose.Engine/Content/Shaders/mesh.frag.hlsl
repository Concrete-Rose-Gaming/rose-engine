// Toon shading: light falls in three flat steps instead of a gradient, then distance haze.
// Binding rules: fragment uniforms are b# in space3.

cbuffer Lighting : register(b0, space3)
{
    float4 ToLight;     // xyz: unit vector towards the light
    float4 ShadowTint;  // multiplies surfaces facing away
    float4 MiddleTint;  // multiplies surfaces the light only grazes
    float4 HazeColor;
    float4 EyeAndHaze;  // xyz: camera position, w: haze start distance
    float4 HazeRange;   // x: 1 / (end - start), or 0 for no haze
};

struct PSInput
{
    float3 Normal : TEXCOORD0;
    float4 Color : TEXCOORD1;
    float4 WorldAndUnlit : TEXCOORD2;
};

float4 main(PSInput input) : SV_Target0
{
    float light = dot(normalize(input.Normal), ToLight.xyz);
    // A step one pixel wide, so the band edges on curved surfaces don't shimmer.
    float w = max(fwidth(light), 1e-4);
    float3 tint = lerp(ShadowTint.rgb, MiddleTint.rgb, smoothstep(0.05 - w, 0.05 + w, light));
    tint = lerp(tint, float3(1, 1, 1), smoothstep(0.55 - w, 0.55 + w, light));
    float3 color = input.Color.rgb * lerp(tint, float3(1, 1, 1), input.WorldAndUnlit.w);

    float distance = length(input.WorldAndUnlit.xyz - EyeAndHaze.xyz);
    float haze = saturate((distance - EyeAndHaze.w) * HazeRange.x);
    return float4(lerp(color, HazeColor.rgb, haze * haze), 1.0);
}
