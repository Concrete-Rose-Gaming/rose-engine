namespace Rose;

/// <summary>
/// Stable identity of a source asset. Lives in the asset's .meta sidecar, so renaming or moving
/// the file never breaks a reference. Scenes serialize these, never object graphs.
/// </summary>
public readonly record struct AssetId(Guid Value)
{
    public static AssetId Parse(string text) => new(Guid.Parse(text));
    public override string ToString() => Value.ToString("N");
}

public enum AssetKind : byte
{
    Unknown = 0,
    Texture = 1,
    Shader = 2,
    /// <summary>Animated sprite: frames placed in one or more atlas pages (textures), plus tags.</summary>
    Sprite = 3,
    /// <summary>3D model: meshes, materials and textures, a node tree, skinning and animation clips.</summary>
    Model = 4,
    /// <summary>Game data: a <see cref="Rose.Data.DataAsset"/> written as JSON, edited in the inspector, like Unity's ScriptableObject.</summary>
    Data = 5,
    /// <summary>Zone map: tiles on stacked floors (walls, ground, stairs).</summary>
    Map = 6,
    /// <summary>A sound effect or a piece of music.</summary>
    Sound = 7,
    /// <summary>A typeface to write text with.</summary>
    Font = 8,
}
