using System.Numerics;
using Rose;
using Rose.Data;
using Sandbox.Sim;

namespace Sandbox;

/// <summary>How one kind of creature is drawn: <c>Content/Looks/*.asset</c>. Change them in the inspector (F1, Windows, Data) while it runs.</summary>
[DataAsset]
public sealed partial class CreatureLook : DataAsset
{
    [DataTip("Which creatures look like this")]
    public SpriteKind Kind = SpriteKind.Rosebud;

    [DataTip("The sprite they are drawn with")]
    public AssetId Sprite;

    [DataTip("Colour multiplied into the sprite")]
    public Vector4 Tint = Vector4.One;

    [DataTip("How much bigger a creature gets at the top of a wave")]
    [DataRange(0, 2)]
    public float WaveGrow = 0.35f;

    [DataTip("How long a wave lasts, in seconds")]
    [DataRange(0.1f, 3)]
    public float WaveSeconds = 0.6f;
}

/// <summary>Everything the Sandbox reads from data, in one place: <c>Content/Settings/sandbox.asset</c>.</summary>
[DataAsset]
public sealed partial class SandboxSettings : DataAsset
{
    public MovementSettings? Movement;
    public List<CreatureLook> Looks = new();
}
