// Pictures in the 3D world that always face the camera: smoke, sparks, snow. The same instances as sprite.vert.hlsl, but their
// width and height go along the camera's own right and up.
// Binding rules: vertex storage buffers are t# in space0, uniforms b# in space1.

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

cbuffer Frame : register(b0, space1) // keep in sync with Rose.Render.BillboardRenderer.FrameUniforms
{
    float4x4 ViewProj; // row-vector memory, so mul(matrix, vector) here (see mesh.vert.hlsl)
    float4 Right;
    float4 Up;
    uint BaseInstance;
};

struct VSOutput
{
    float2 Uv : TEXCOORD0;
    float4 Color : TEXCOORD1;
    float3 World : TEXCOORD2;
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
    float2 turned = float2(local.x * cs - local.y * sn, local.x * sn + local.y * cs);

    VSOutput o;
    o.World = s.Position + Right.xyz * turned.x + Up.xyz * turned.y;
    o.Position = mul(ViewProj, float4(o.World, 1.0));
    o.Uv = s.Uv.xy + float2(corner.x, 1.0 - corner.y) * s.Uv.zw;
    o.Color = s.Color;
    return o;
}
