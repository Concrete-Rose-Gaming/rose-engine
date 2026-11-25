// SDL_GPU binding rules: fragment sampled textures are t#/s# in space2.
Texture2D<float4> SpriteTexture : register(t0, space2);
SamplerState SpriteSampler : register(s0, space2);

struct PSInput
{
    float2 Uv : TEXCOORD0;
    float4 Color : TEXCOORD1;
};

float4 main(PSInput input) : SV_Target0
{
    return SpriteTexture.Sample(SpriteSampler, input.Uv) * input.Color;
}
