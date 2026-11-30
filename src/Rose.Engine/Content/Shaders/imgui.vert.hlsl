// Dear ImGui geometry: plain indexed triangles with a vertex buffer (ImDrawVert: float2 pos, float2 uv,
// ubyte4 color). SDL_GPU binding rules: vertex uniforms are b# in space1; vertex inputs are TEXCOORD#
// by location. Positions are in ImGui's pixels (y down); Scale and Translate map them to clip space.

cbuffer Frame : register(b0, space1)
{
    float2 Scale;
    float2 Translate;
};

struct VSInput
{
    float2 Position : TEXCOORD0;
    float2 Uv : TEXCOORD1;
    float4 Color : TEXCOORD2;
};

struct VSOutput
{
    float2 Uv : TEXCOORD0;
    float4 Color : TEXCOORD1;
    float4 Position : SV_Position;
};

VSOutput main(VSInput input)
{
    VSOutput o;
    o.Position = float4(input.Position * Scale + Translate, 0.0, 1.0);
    o.Uv = input.Uv;
    o.Color = input.Color;
    return o;
}
