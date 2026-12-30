// Shared by mesh.frag.hlsl and model.frag.hlsl: the frame's light, in one of two looks.
//   Toon (default): light falls in three flat steps, colours are what the screen shows, then distance haze.
//   Realistic: physically based (glTF metal/roughness), sun with shadows, sky and ground ambient, haze,
//   exposure and filmic tone mapping. Colours are linear inside and encoded for the screen at the end.
// Binding rules: fragment samplers are t#/s# in space2, uniforms b# in space3.

cbuffer Lighting : register(b0, space3) // keep in sync with Rose.Render.LightingUniforms
{
    float4 ToLight;      // xyz: unit vector towards the sun; w: 1 for the realistic look
    float4 ShadowTint;   // toon: multiplies surfaces facing away
    float4 MiddleTint;   // toon: surfaces the light only grazes
    float4 HazeColor;    // as the screen shows it
    float4 EyeAndHaze;   // xyz: camera position, w: haze start distance
    float4 HazeRange;    // x: 1 / (end - start) or 0; y: exposure; z: 1 when alpha is how much brighter than the screen a surface is
    float4 ShadowParams; // x: 1 when there is a shadow map; y: 1 / its size in texels; z: one texel in world units
    float4 SunColor;     // linear, times intensity
    float4 SkyColor;     // linear ambient from above
    float4 GroundColor;  // linear ambient from below
    float4x4 ShadowMatrix; // world to the shadow map's clip space (row-vector memory: mul(matrix, vector))
};

Texture2D<float> ShadowMap : register(t0, space2);
SamplerComparisonState ShadowSampler : register(s0, space2);

static const float PI = 3.14159265;

float3 ToLinear(float3 c) { return pow(max(c, 0.0), 2.2); }
float3 ToScreen(float3 c) { return pow(saturate(c), 1.0 / 2.2); }

float3 Haze(float3 color, float3 world, float3 hazeColor)
{
    float distance = length(world - EyeAndHaze.xyz);
    float haze = saturate((distance - EyeAndHaze.w) * HazeRange.x);
    return lerp(color, hazeColor, haze * haze);
}

float3 Toon(float3 color, float3 n, float3 world, float unlit)
{
    float light = dot(n, ToLight.xyz);
    // A step one pixel wide, so the band edges on curved surfaces don't shimmer.
    float w = max(fwidth(light), 1e-4);
    float3 tint = lerp(ShadowTint.rgb, MiddleTint.rgb, smoothstep(0.05 - w, 0.05 + w, light));
    tint = lerp(tint, float3(1, 1, 1), smoothstep(0.55 - w, 0.55 + w, light));
    return Haze(color * lerp(tint, float3(1, 1, 1), unlit), world, HazeColor.rgb);
}

// 0 in shadow, 1 in sun. Sixteen-tap soft edge from hardware-filtered comparisons; the point is pushed out
// along its normal first so surfaces don't shadow themselves.
float Sunlight(float3 world, float3 n)
{
    if (ShadowParams.x < 0.5) return 1.0;
    float texel = ShadowParams.y;
    float slope = saturate(1.0 - dot(n, ToLight.xyz));
    float4 clip = mul(ShadowMatrix, float4(world + n * ShadowParams.z * (1.0 + 2.0 * slope), 1.0));
    float2 uv = float2(clip.x * 0.5 + 0.5, 0.5 - clip.y * 0.5);
    if (any(uv < 0.0) || any(uv > 1.0) || clip.z > 1.0) return 1.0;
    float lit = 0;
    [unroll] for (int y = -1; y <= 2; y++)
    [unroll] for (int x = -1; x <= 2; x++)
        lit += ShadowMap.SampleCmpLevelZero(ShadowSampler, uv + (float2(x, y) - 0.5) * texel, clip.z);
    // Fade out towards the edge of the map, so the end of the shadows is not a line.
    float2 edge = saturate((0.5 - abs(uv - 0.5)) * 12.0);
    return lerp(1.0, lit / 16.0, edge.x * edge.y);
}

// ACES filmic curve (Narkowicz fit): keeps bright sunlight from clipping and gives colours some weight.
float3 Filmic(float3 x)
{
    x *= HazeRange.y;
    return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14));
}

// Split-sum environment approximation (Karis, mobile): how much ambient light a surface mirrors.
float3 EnvironmentBrdf(float3 f0, float roughness, float nv)
{
    const float4 c0 = float4(-1, -0.0275, -0.572, 0.022);
    const float4 c1 = float4(1, 0.0425, 1.04, -0.04);
    float4 r = roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * nv)) * r.x + r.y;
    float2 ab = float2(-1.04, 1.04) * a004 + r.zw;
    return f0 * ab.x + ab.y;
}

// albedo, emissive: linear. Returns the colour for the screen. shine: how much of what is behind a see-through surface
// its mirroring hides, so that glass keeps its highlights however clear it is. bright: how much brighter than the screen it is,
// because it gives off light or mirrors the sun.
float3 Realistic(float3 albedo, float3 n, float3 world, float roughness, float metallic, float occlusion, float3 emissive, float unlit, out float shine, out float bright)
{
    float3 v = normalize(EyeAndHaze.xyz - world);
    float3 l = ToLight.xyz;
    float3 h = normalize(l + v);
    float nl = saturate(dot(n, l));
    float nv = max(dot(n, v), 1e-3);
    float nh = saturate(dot(n, h));
    float vh = saturate(dot(v, h));
    roughness = clamp(roughness, 0.045, 1.0);
    float a = roughness * roughness;
    float a2 = a * a;
    float3 f0 = lerp(float3(0.04, 0.04, 0.04), albedo, metallic);
    float3 diffuseColor = albedo * (1.0 - metallic);

    float d = nh * nh * (a2 - 1.0) + 1.0;
    float D = a2 / (PI * d * d);
    float k = (roughness + 1.0) * (roughness + 1.0) / 8.0;
    float G = (nl / (nl * (1.0 - k) + k)) * (nv / (nv * (1.0 - k) + k));
    float3 F = f0 + (1.0 - f0) * pow(1.0 - vh, 5.0);
    float3 specular = D * G * F / max(4.0 * nl * nv, 1e-4);
    float3 sun = SunColor.rgb * nl * Sunlight(world, n);

    // Ambient: sky above, bounce from the ground below, for both the diffuse light and what the surface mirrors.
    float3 sky = lerp(GroundColor.rgb, SkyColor.rgb, saturate(n.y * 0.5 + 0.5));
    float3 r = reflect(-v, n);
    float3 mirrored = lerp(GroundColor.rgb, SkyColor.rgb, saturate(r.y * 0.5 + 0.5));
    float3 mirror = specular * sun + mirrored * EnvironmentBrdf(f0, roughness, nv) * occlusion;
    float3 color = diffuseColor * ((1.0 - F) / PI * sun + sky * occlusion) + mirror + emissive;
    shine = dot(Filmic(mirror), float3(0.2126, 0.7152, 0.0722)) * (1.0 - unlit);
    float3 lit = (diffuseColor * ((1.0 - F) / PI * sun + sky * occlusion) + mirror) * HazeRange.y;
    bright = (max(max(lit.r, max(lit.g, lit.b)) - 2.0, 0.0) + max(emissive.r, max(emissive.g, emissive.b)) * HazeRange.y) * (1.0 - unlit);
    color = Haze(color, world, ToLinear(HazeColor.rgb) * (SkyColor.rgb + SunColor.rgb * 0.25));
    float3 screen = ToScreen(Filmic(color));
    return lerp(screen, ToScreen(albedo), unlit);
}
