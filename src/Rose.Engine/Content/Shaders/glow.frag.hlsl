// The light that spills over from what is bright. The picture is made smaller step by step, starting from what glows in it, and
// each step is then spread and laid over the bigger one before it.
// SDL_GPU binding rules: fragment sampled textures are t#/s# in space2, uniforms b# in space3.
Texture2D<float4> Picture : register(t0, space2);
SamplerState PictureSampler : register(s0, space2);

cbuffer Glow : register(b0, space3) // keep in sync with Rose.Render.EffectsRenderer.GlowUniforms
{
    float2 Texel;   // the size of a pixel of Picture
    float Step;     // 0: take out what glows, 1: make smaller, 2: spread
    float From;     // 0: how bright something has to be to glow
    float Spread;   // 2: how much of the smaller step shows, against the bigger
};

float3 ToLinear(float3 c) { return pow(max(c, 0.0), 2.2); }

float3 Glowing(float2 uv)
{
    // The alpha of the picture is how much brighter than the screen a surface is.
    float4 c = Picture.SampleLevel(PictureSampler, uv, 0);
    float bright = max(c.r, max(c.g, c.b));
    float over = From < 1.0 ? saturate((bright - From) / (1.0 - From)) : 0.0;
    return ToLinear(c.rgb) * (over * over + min(c.a, 12.0));
}

// Four samples, of which none may outshine the others: a single bright pixel would flicker as things move.
float3 Even(float3 a, float3 b, float3 c, float3 d)
{
    float4 w = float4(max(a.r, max(a.g, a.b)), max(b.r, max(b.g, b.b)), max(c.r, max(c.g, c.b)), max(d.r, max(d.g, d.b)));
    w = 1.0 / (1.0 + w);
    return (a * w.x + b * w.y + c * w.z + d * w.w) / dot(w, 1.0);
}

float3 Smaller(float2 uv)
{
    // Thirteen samples in five overlapping squares, so that thin things don't come and go.
    #define AT(x, y) Picture.SampleLevel(PictureSampler, uv + Texel * float2(x, y), 0).rgb
    float3 middle = AT(-1, -1) + AT(1, -1) + AT(-1, 1) + AT(1, 1);
    float3 corners = AT(-2, -2) + AT(2, -2) + AT(-2, 2) + AT(2, 2);
    float3 edges = AT(0, -2) + AT(-2, 0) + AT(2, 0) + AT(0, 2);
    return middle * 0.125 + corners * 0.03125 + edges * 0.0625 + AT(0, 0) * 0.125;
}

float3 Wider(float2 uv)
{
    float3 sum = AT(0, 0) * 4.0;
    sum += (AT(-1, 0) + AT(1, 0) + AT(0, -1) + AT(0, 1)) * 2.0;
    sum += AT(-1, -1) + AT(1, -1) + AT(-1, 1) + AT(1, 1);
    return sum / 16.0;
}

float4 main(float2 uv : TEXCOORD0) : SV_Target0
{
    if (Step < 0.5)
        return float4(Even(Glowing(uv + Texel * float2(-1, -1)), Glowing(uv + Texel * float2(1, -1)), Glowing(uv + Texel * float2(-1, 1)), Glowing(uv + Texel * float2(1, 1))), 1.0);
    if (Step < 1.5) return float4(Smaller(uv), 1.0);
    return float4(Wider(uv), Spread);
}
