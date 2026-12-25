// A flag in the wind: a grid of cells made from SV_VertexID, bent by travelling waves. There is no vertex
// buffer. Binding rules: vertex uniforms are b# in space1.

cbuffer Flag : register(b0, space1)
{
    float4x4 ViewProj;  // uploaded from System.Numerics (row-vector) memory, so mul(matrix, vector) here
    float4 AxisX;       // world.x = dot(AxisX, float4(local, 1)), as in mesh.vert
    float4 AxisY;
    float4 AxisZ;
    float4 SizeTimeWind; // xy: width and height, z: seconds, w: strength of the wind
    uint4 Cells;         // xy: columns and rows
};

struct VSOutput
{
    float2 Uv : TEXCOORD0;
    float3 Normal : TEXCOORD1; // in the flag's own space, so its light stays put when the view turns
    float4 Position : SV_Position;
};

static const float2 Corners[6] =
{
    float2(0, 0), float2(1, 0), float2(0, 1),
    float2(0, 1), float2(1, 0), float2(1, 1),
};

// u runs from the pole to the free end, v from the top down. The pole is at x = 0 and the top at y = 0.
float3 Cloth(float2 p)
{
    float w = SizeTimeWind.x, h = SizeTimeWind.y, t = SizeTimeWind.z, wind = SizeTimeWind.w;
    float free = p.x * (1.6 - 0.6 * p.x); // held at the pole, loose at the end
    float gust = 0.85 + 0.15 * sin(t * 0.7) + 0.10 * sin(t * 1.9 + 1.0);
    float z = sin(p.x * 8.2 - t * 5.0 + p.y * 1.1) * 0.085
            + sin(p.x * 14.5 - t * 8.3 - p.y * 2.3) * 0.028
            + sin(p.x * 4.0 - t * 2.1 + p.y * 3.0) * 0.040;
    z *= free * wind * gust;
    float lift = sin(p.x * 5.0 - t * 4.2) * 0.022 * free * wind;
    float sag = 0.055 * p.x * p.x * (1.5 - 0.5 * wind);
    return float3(p.x * w * (1.0 - 0.07 * wind * gust), -p.y * h + (lift - sag) * h, z * w);
}

VSOutput main(uint vertexId : SV_VertexID)
{
    uint cell = vertexId / 6;
    float2 at = float2(cell % Cells.x, cell / Cells.x) + Corners[vertexId % 6];
    float2 uv = at / float2(Cells.xy);

    float3 local = Cloth(uv);
    const float e = 0.004;
    float3 along = Cloth(uv + float2(e, 0)) - Cloth(uv - float2(e, 0));
    float3 down = Cloth(uv + float2(0, e)) - Cloth(uv - float2(0, e));

    float4 p = float4(local, 1.0);
    VSOutput o;
    o.Position = mul(ViewProj, float4(dot(AxisX, p), dot(AxisY, p), dot(AxisZ, p), 1.0));
    o.Normal = cross(down, along); // towards -z, which faces the viewer of an unturned flag
    o.Uv = uv;
    return o;
}
