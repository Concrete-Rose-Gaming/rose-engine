// Instanced sprite quads. One storage buffer of instances, no vertex buffer: the six corners of each
// quad come from SV_VertexID. SDL_GPU binding rules: vertex storage buffers are t# in space0,
// vertex uniforms are b# in space1.

struct SpriteInstance // keep in sync with Rose.Render.SpriteInstance (64 bytes)
{
    float3 Position;
    float Rotation;
    float2 Size;
    float2 Origin;
    float4 Uv;     // x, y, width, height; v grows downward
    float4 Color;  // premultiplied
};

StructuredBuffer<SpriteInstance> Instances : register(t0, space0);

cbuffer Frame : register(b0, space1)
{
    float4x4 ViewProj; // uploaded from System.Numerics (row-vector) memory, so mul(matrix, vector) here
    uint BaseInstance;
};

struct VSOutput
{
    float2 Uv : TEXCOORD0;
    float4 Color : TEXCOORD1;
    float4 Position : SV_Position;
};

static const float2 Corners[6] =
{
    float2(0, 0), float2(1, 0), float2(0, 1),
    float2(0, 1), float2(1, 0), float2(1, 1),
};

VSOutput main(uint vertexId : SV_VertexID, uint instanceId : SV_InstanceID)
{
    SpriteInstance s = Instances[BaseInstance + instanceId];
    float2 corner = Corners[vertexId];
    float2 local = (corner - s.Origin) * s.Size;
    float sn, cs;
    sincos(s.Rotation, sn, cs);
    float2 rotated = float2(local.x * cs - local.y * sn, local.x * sn + local.y * cs);

    VSOutput o;
    o.Position = mul(ViewProj, float4(s.Position.xy + rotated, s.Position.z, 1.0));
    // World +y is up, texture v is down: the quad's bottom edge samples the bottom of the rect.
    o.Uv = s.Uv.xy + float2(corner.x, 1.0 - corner.y) * s.Uv.zw;
    o.Color = s.Color;
    return o;
}
