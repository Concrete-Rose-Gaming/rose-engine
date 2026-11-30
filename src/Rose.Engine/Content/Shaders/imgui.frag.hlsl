// Dear ImGui: straight alpha vertex colour times the (straight alpha) font/texture sample.
// SDL_GPU binding rules: fragment sampled textures are t#/s# in space2.
Texture2D<float4> UiTexture : register(t0, space2);
SamplerState UiSampler : register(s0, space2);

struct PSInput
{
    float2 Uv : TEXCOORD0;
    float4 Color : TEXCOORD1;
};

float4 main(PSInput input) : SV_Target0
{
    return input.Color * UiTexture.Sample(UiSampler, input.Uv);
}
