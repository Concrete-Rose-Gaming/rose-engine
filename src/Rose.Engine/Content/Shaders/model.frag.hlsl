// Models: base colour texture times vertex colour. The toon look uses only that; the realistic look adds the
// normal, metal/roughness, occlusion and emissive maps (glTF's material model), all lit by lighting.hlsli.
// Binding rules: fragment samplers are t#/s# in space2, uniforms b# in space3. Slot 0 is the shadow map.
#include "lighting.hlsli"

Texture2D<float4> BaseColor : register(t1, space2);
SamplerState BaseSampler : register(s1, space2);
Texture2D<float4> NormalMap : register(t2, space2);
SamplerState NormalSampler : register(s2, space2);
Texture2D<float4> MetalRough : register(t3, space2);
SamplerState MetalRoughSampler : register(s3, space2);
Texture2D<float4> Occlusion : register(t4, space2);
SamplerState OcclusionSampler : register(s4, space2);
Texture2D<float4> Emission : register(t5, space2);
SamplerState EmissionSampler : register(s5, space2);

cbuffer Material : register(b1, space3) // keep in sync with Rose.Render.MaterialUniforms
{
    float4 MaterialParams; // x: alpha cutoff (0 = opaque), y: normal scale (0 = no normal map), z: metallic, w: roughness
    float4 MaterialMore;   // x: occlusion strength, yzw: emissive (linear)
    float4 MaterialClear;  // x: 1 when what is behind shows through, y: opacity, z: 1 when the picture's alpha counts
};

struct PSInput
{
    float3 Normal : TEXCOORD0;
    float4 Color : TEXCOORD1;
    float4 WorldAndUnlit : TEXCOORD2;
    float2 Uv : TEXCOORD3;
    float4 Tangent : TEXCOORD4;
    bool Front : SV_IsFrontFace;
};

float4 main(PSInput input) : SV_Target0
{
    float4 texel = BaseColor.Sample(BaseSampler, input.Uv);
    if (texel.a < MaterialParams.x) discard;

    float3 n = normalize(input.Normal);
    float sideSign = input.Front ? 1.0 : -1.0; // double-sided surfaces: the back is lit as its own front
    n *= sideSign;
    float3 world = input.WorldAndUnlit.xyz;
    float unlit = input.WorldAndUnlit.w;
    // The colour is multiplied by this, which is what the blending expects.
    float cover = MaterialClear.z > 0.5 ? texel.a : 1.0;
    float alpha = MaterialClear.x > 0.5 ? cover * MaterialClear.y * input.Color.a : 1.0;
    bool solid = MaterialClear.x < 0.5;
    if (ToLight.w < 0.5) return float4(Toon(texel.rgb * input.Color.rgb, n, world, unlit) * alpha, solid ? 1.0 - HazeRange.z : alpha);

    if (MaterialParams.y != 0)
    {
        float3 t = input.Tangent.xyz - n * dot(n, input.Tangent.xyz);
        float tl = length(t);
        if (tl > 1e-5)
        {
            t /= tl;
            float3 b = cross(n, t) * input.Tangent.w * sideSign;
            float3 m = NormalMap.Sample(NormalSampler, input.Uv).xyz * 2.0 - 1.0;
            m.xy *= MaterialParams.y;
            n = normalize(t * m.x + b * m.y + n * max(m.z, 1e-3));
        }
    }
    float4 mr = MetalRough.Sample(MetalRoughSampler, input.Uv);
    float occlusion = lerp(1.0, Occlusion.Sample(OcclusionSampler, input.Uv).r, MaterialMore.x);
    float3 emissive = ToLinear(Emission.Sample(EmissionSampler, input.Uv).rgb) * MaterialMore.yzw;
    // Colour textures and vertex colours hold screen values: light works on linear ones.
    float3 albedo = ToLinear(texel.rgb * input.Color.rgb);
    float shine, bright;
    float3 color = Realistic(albedo, n, world, MaterialParams.w * mr.g, MaterialParams.z * mr.b, occlusion, emissive, unlit, shine, bright);
    if (solid) return float4(color, HazeRange.z > 0.5 ? bright : 1.0); // see HazeRange
    alpha = 1.0 - (1.0 - alpha) * (1.0 - shine * cover * input.Color.a);
    return float4(color * alpha, alpha);
}
