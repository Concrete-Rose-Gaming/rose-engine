// Dear ImGui: straight-alpha vertex colour, premultiplied here, times a premultiplied texture sample
// (the backend premultiplies ImGui's own textures; engine textures already are).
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
    float4 c = float4(input.Color.rgb * input.Color.a, input.Color.a);
    return c * UiTexture.Sample(UiSampler, input.Uv);
}
