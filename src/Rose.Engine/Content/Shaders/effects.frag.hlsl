// The last look of a picture: the glow, then its colours, then darker corners.
// SDL_GPU binding rules: fragment sampled textures are t#/s# in space2, uniforms b# in space3.
Texture2D<float4> Picture : register(t0, space2);
SamplerState PictureSampler : register(s0, space2);
Texture2D<float4> Glow : register(t1, space2);
SamplerState GlowSampler : register(s1, space2);

cbuffer Effects : register(b0, space3) // keep in sync with Rose.Render.EffectsRenderer.EffectsUniforms
{
    float4 Tint;      // rgb: multiplies the colours; w: brightness
    float4 Look;      // x: contrast, y: saturation, z: vignette, w: glow
    float4 Corners;   // rgb: the colour of the corners; w: width over height
};

float3 ToLinear(float3 c) { return pow(max(c, 0.0), 2.2); }
float3 ToScreen(float3 c) { return pow(saturate(c), 1.0 / 2.2); }

float4 main(float2 uv : TEXCOORD0) : SV_Target0
{
    float3 color = Picture.SampleLevel(PictureSampler, uv, 0).rgb;
    if (Look.w > 0.0) color = ToScreen(ToLinear(color) + Glow.SampleLevel(GlowSampler, uv, 0).rgb * Look.w);
    color = saturate(color * Tint.rgb * Tint.w);
    color = (color - 0.5) * Look.x + 0.5;
    color = lerp(dot(color, float3(0.2126, 0.7152, 0.0722)).xxx, color, Look.y);
    float2 away = (uv - 0.5) * 2.0;
    // Round in a square picture, and following the edges of a wide one.
    float corner = smoothstep(0.35, 1.5, length(away * lerp(1.0, float2(Corners.w, 1.0) / max(Corners.w, 1.0), 0.35)));
    color = lerp(color, Corners.rgb, saturate(corner * Look.z));
    return float4(saturate(color), 1.0);
}
