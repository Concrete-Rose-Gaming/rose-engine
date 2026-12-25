// Cloth with soft folds, seen from either side.
Texture2D<float4> FlagTexture : register(t0, space2);
SamplerState FlagSampler : register(s0, space2);

struct PSInput
{
    float2 Uv : TEXCOORD0;
    float3 Normal : TEXCOORD1;
};

float4 main(PSInput input) : SV_Target0
{
    float3 n = normalize(input.Normal);
    if (n.z > 0) n = -n; // thin cloth: both sides are lit alike
    float light = dot(n, normalize(float3(-0.62, 0.35, -0.70)));
    float shade = lerp(0.42, 1.06, smoothstep(0.15, 0.95, light));
    float gleam = pow(saturate(light), 5.0) * 0.10; // so that black cloth has folds too
    float3 color = FlagTexture.Sample(FlagSampler, input.Uv).rgb;
    return float4(saturate(color * shade + gleam), 1.0);
}
