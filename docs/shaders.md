# Shaders of your own

A shader is a small program for the graphics card that works out every pixel. With one of your own you can change the whole picture of a camera: an
old television, heat over a desert, being under water. For glow and colours alone, [Camera Effects](cameras.md) needs no shader.

1. Press **New** in Content, choose **New shader**, and give it a name. It opens in the editor.
2. Add a **Picture Shader** to the camera's object and choose the shader in it.
3. Change the shader and save it with Ctrl+S. The picture changes a moment later. A mistake is shown behind its line.

While the camera is selected you see it in the corner of a 3D scene view, and everywhere when you play. Texts, buttons and menus on the screen are not
changed. Several Picture Shaders on one camera are done one after another.

## What is in it

Shaders are written in HLSL. This one lets the picture wave, as under water. Its first lines are the same in every shader:

```hlsl
Texture2D<float4> Picture : register(t0, space2);
SamplerState PictureSampler : register(s0, space2);

cbuffer Step : register(b0, space3)
{
    float2 Size;     // of the picture, in pixels
    float Seconds;   // since the scene started
    float Amount;    // the fields of the Picture Shader
    float4 Color;
    float4 Numbers;
};

float4 main(float2 uv : TEXCOORD0) : SV_Target0
{
    float2 wave = float2(sin(uv.y * 20.0 + Seconds * 2.0), cos(uv.x * 15.0 + Seconds * 1.7));
    float4 color = Picture.SampleLevel(PictureSampler, uv + wave * 0.005 * Amount, 0);
    color.rgb *= lerp(1.0, Color.rgb, Amount);
    return color;
}
```

- `main` runs once for each pixel. `uv` is its place: (0, 0) is the top left of the picture, (1, 1) the bottom right.
- `Picture.SampleLevel(PictureSampler, place, 0)` is the colour of what the camera sees at a place. It need not be the same place.
- What `main` returns is the new colour. The last number of it says how much the pixel glows, so return the one you got.

Big square pixels, as many across as the first of **Numbers** says:

```hlsl
Texture2D<float4> Picture : register(t0, space2);
SamplerState PictureSampler : register(s0, space2);

cbuffer Step : register(b0, space3)
{
    float2 Size;
    float Seconds;
    float Amount;
    float4 Color;
    float4 Numbers;
};

float4 main(float2 uv : TEXCOORD0) : SV_Target0
{
    float across = max(Numbers.x, 1.0);
    float2 pixels = float2(across, round(across * Size.y / Size.x));
    return Picture.SampleLevel(PictureSampler, (floor(uv * pixels) + 0.5) / pixels, 0);
}
```

A second picture, from the **Picture** field, is there with two more lines. It repeats, which suits noise and scratches:

```hlsl
Texture2D<float4> Picture : register(t0, space2);
SamplerState PictureSampler : register(s0, space2);
Texture2D<float4> Noise : register(t1, space2);
SamplerState NoiseSampler : register(s1, space2);

float4 main(float2 uv : TEXCOORD0) : SV_Target0
{
    float4 color = Picture.SampleLevel(PictureSampler, uv, 0);
    color.rgb *= Noise.SampleLevel(NoiseSampler, uv * 4.0, 0).rgb;
    return color;
}
```

## From a script

The fields can be keys of an animation, or set by a script:

```csharp
public partial class UnderWater : Behaviour
{
    public float Surface = 0;

    public override void Update(float seconds)
    {
        if (Object.Get<PictureShader>() is { } water) water.Amount = Object.WorldPosition.Y < Surface ? 1 : 0;
    }
}
```

At an **Amount** of 0 the shader is left out and costs nothing.

On a Mac the editor cannot make shaders yet.
