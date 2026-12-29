using Rose.Formats;

namespace Rose.Forge;

/// <summary>TrueType and OpenType fonts to .rfont. The font is kept whole: a game draws the letters it shows, at the size it shows them.</summary>
public sealed class FontImporter : IImporter
{
    public string Name => "font";
    public int Version => 1;
    public AssetKind Kind => AssetKind.Font;
    public bool Handles(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ttf" or ".otf";

    public ImportOutput Import(ImportInput input)
    {
        FontFile.Check(input.Source);
        using var ms = new MemoryStream();
        new FontFile { Data = input.Source }.Write(ms);
        return new ImportOutput(ms.ToArray(), ".rfont");
    }
}
