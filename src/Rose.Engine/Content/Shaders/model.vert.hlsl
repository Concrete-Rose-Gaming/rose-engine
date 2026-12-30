// Skinned, instanced models. Each vertex follows up to four bones; a bone matrix is three float4 rows in the
// Bones buffer, and each instance says where its pose's bones start. Rigid parts are bones with weight 1.
// Binding rules: vertex storage buffers are t# in space0, uniforms b# in space1.

struct ModelInstance // keep in sync with Rose.Render.ModelInstance (80 bytes)
{
    float4 AxisX;
    float4 AxisY;
    float4 AxisZ;
    float4 Tint;
    float Unlit;
    uint BoneBase; // index of the instance's first bone
    uint Skin;     // RGBA8 for vertices whose alpha marks skin (< 0.25)
    uint Paint;    // RGBA8 for vertices whose alpha marks paint (0.25 .. 0.75)
};

float4 Unpack(uint c) { return float4(c & 0xFF, (c >> 8) & 0xFF, (c >> 16) & 0xFF, c >> 24) / 255.0; }

StructuredBuffer<ModelInstance> Instances : register(t0, space0);
StructuredBuffer<float4> Bones : register(t1, space0);

cbuffer Frame : register(b0, space1)
{
    float4x4 ViewProj; // row-vector memory, so mul(matrix, vector) here (see mesh.vert.hlsl)
    uint BaseInstance;
    uint Flags;     // 1: the colour is SurfaceColor and not the vertices'; 2: the size of the thing counts for its texture layout
    float2 UvScale;
    float4 SurfaceColor;
};

struct VSInput
{
    float3 Position : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    float4 Tangent : TEXCOORD2;
    float2 Uv : TEXCOORD3;
    float4 Color : TEXCOORD4;
    uint4 Joints : TEXCOORD5;
    float4 Weights : TEXCOORD6;
};

struct VSOutput
{
    float3 Normal : TEXCOORD0;
    float4 Color : TEXCOORD1;
    float4 WorldAndUnlit : TEXCOORD2;
    float2 Uv : TEXCOORD3;
    float4 Tangent : TEXCOORD4; // xyz in world space, w: which way the bitangent runs
    float4 Position : SV_Position;
};

VSOutput main(VSInput v, uint instanceId : SV_InstanceID)
{
    ModelInstance m = Instances[BaseInstance + instanceId];

    // Blend the bone matrices first, then move the vertex once.
    float4 r0 = 0, r1 = 0, r2 = 0;
    [unroll] for (int i = 0; i < 4; i++)
    {
        uint b = (m.BoneBase + v.Joints[i]) * 3;
        float w = v.Weights[i];
        r0 += w * Bones[b];
        r1 += w * Bones[b + 1];
        r2 += w * Bones[b + 2];
    }
    float4 local = float4(v.Position, 1.0);
    float4 posed = float4(dot(r0, local), dot(r1, local), dot(r2, local), 1.0);
    float3 bentNormal = float3(dot(r0.xyz, v.Normal), dot(r1.xyz, v.Normal), dot(r2.xyz, v.Normal));
    float3 world = float3(dot(m.AxisX, posed), dot(m.AxisY, posed), dot(m.AxisZ, posed));
    float3 bentTangent = float3(dot(r0.xyz, v.Tangent.xyz), dot(r1.xyz, v.Tangent.xyz), dot(r2.xyz, v.Tangent.xyz));

    VSOutput o;
    o.Position = mul(ViewProj, float4(world, 1.0));
    o.Normal = float3(
        dot(cross(m.AxisY.xyz, m.AxisZ.xyz), bentNormal),
        dot(cross(m.AxisZ.xyz, m.AxisX.xyz), bentNormal),
        dot(cross(m.AxisX.xyz, m.AxisY.xyz), bentNormal));
    // Vertex alpha marks what the instance recolours: skin, a team's paint, or nothing.
    float4 recolour = v.Color.a < 0.25 ? Unpack(m.Skin) : (v.Color.a < 0.75 ? Unpack(m.Paint) : float4(1, 1, 1, 1));
    o.Color = float4((Flags & 1) != 0 ? SurfaceColor.rgb : v.Color.rgb * recolour.rgb, 1.0) * m.Tint;
    o.WorldAndUnlit = float4(world, m.Unlit);
    // Tangents run along the surface, so they move like points (no cofactor needed).
    o.Tangent = float4(dot(m.AxisX.xyz, bentTangent), dot(m.AxisY.xyz, bentTangent), dot(m.AxisZ.xyz, bentTangent), v.Tangent.w);
    o.Uv = v.Uv * UvScale;
    if ((Flags & 2) != 0)
    {
        // How much longer the thing's own turn and size make a step along the picture, across and up.
        float3 up = cross(bentNormal, bentTangent);
        o.Uv *= float2(length(o.Tangent.xyz), length(float3(dot(m.AxisX.xyz, up), dot(m.AxisY.xyz, up), dot(m.AxisZ.xyz, up))));
    }
    return o;
}
