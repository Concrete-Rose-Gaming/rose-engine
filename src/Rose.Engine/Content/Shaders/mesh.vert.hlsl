// Instanced meshes. Vertices come from a vertex buffer (SDL_GPU: attribute N is TEXCOORDN), instances
// from a storage buffer. Binding rules: vertex storage buffers are t# in space0, uniforms b# in space1.

struct MeshInstance // keep in sync with Rose.Render.MeshInstance (80 bytes)
{
    float4 AxisX; // world.x = dot(AxisX, float4(local, 1)), and so on. Rows spelled out, so there is
    float4 AxisY; // no matrix packing order to get wrong between SPIR-V, DXIL and MSL.
    float4 AxisZ;
    float4 Tint;
    float4 Params; // x: unlit 0..1, y: roughness (0 = the default 0.85), z: metalness
};

StructuredBuffer<MeshInstance> Instances : register(t0, space0);

cbuffer Frame : register(b0, space1)
{
    float4x4 ViewProj; // uploaded from System.Numerics (row-vector) memory, so mul(matrix, vector) here
    uint BaseInstance;
};

struct VSInput
{
    float3 Position : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    float4 Color : TEXCOORD2;
};

struct VSOutput
{
    float3 Normal : TEXCOORD0;
    float4 Color : TEXCOORD1;
    float4 WorldAndUnlit : TEXCOORD2;
    float2 Surface : TEXCOORD3;
    float4 Position : SV_Position;
};

VSOutput main(VSInput v, uint instanceId : SV_InstanceID)
{
    MeshInstance m = Instances[BaseInstance + instanceId];
    float4 local = float4(v.Position, 1.0);
    float3 world = float3(dot(m.AxisX, local), dot(m.AxisY, local), dot(m.AxisZ, local));

    VSOutput o;
    o.Position = mul(ViewProj, float4(world, 1.0));
    // Cofactor matrix: keeps normals right under non-uniform scale without sending an inverse.
    o.Normal = float3(
        dot(cross(m.AxisY.xyz, m.AxisZ.xyz), v.Normal),
        dot(cross(m.AxisZ.xyz, m.AxisX.xyz), v.Normal),
        dot(cross(m.AxisX.xyz, m.AxisY.xyz), v.Normal));
    o.Color = v.Color * m.Tint;
    o.WorldAndUnlit = float4(world, m.Params.x);
    o.Surface = float2(m.Params.y > 0 ? m.Params.y : 0.85, m.Params.z);
    return o;
}
