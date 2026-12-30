// One triangle that covers the whole target, for passes over a finished picture. No buffers: the corners come from the vertex number.
struct VSOutput
{
    float2 Uv : TEXCOORD0; // (0, 0) is the top left
    float4 Position : SV_Position;
};

VSOutput main(uint vertexId : SV_VertexID)
{
    VSOutput o;
    o.Uv = float2((vertexId << 1) & 2, vertexId & 2);
    o.Position = float4(o.Uv.x * 2.0 - 1.0, 1.0 - o.Uv.y * 2.0, 0.0, 1.0);
    return o;
}
