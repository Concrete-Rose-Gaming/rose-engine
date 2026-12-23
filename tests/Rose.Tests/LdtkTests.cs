using System.Text;
using System.Text.Json.Nodes;
using Rose.Formats;
using Rose.Forge;
using Rose.Maps;
using Sandbox.Sim;

namespace Rose.Tests;

public sealed class LdtkTests
{
    private static readonly string Source = Path.Combine(RepoRoot(), "games/Sandbox/Content/Maps/crossing.ldtk");

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "RoseEngine.slnx"))) dir = Path.GetDirectoryName(dir) ?? throw new Exception("not in the repo");
        return dir;
    }

    private static byte[] Import(byte[] source, params (string Key, string Value)[] settings)
    {
        var meta = new MetaFile { Id = new AssetId(Guid.NewGuid()) };
        foreach (var (k, v) in settings) meta.Settings[k] = v;
        return new LdtkImporter().Import(new ImportInput("test.ldtk", source, meta)).Data;
    }

    private static string Refused(Action<JsonNode> edit, params (string, string)[] settings)
    {
        var json = JsonNode.Parse(File.ReadAllBytes(Source))!;
        edit(json);
        return Assert.Throws<InvalidDataException>(() => Import(Encoding.UTF8.GetBytes(json.ToJsonString()), settings)).Message;
    }

    private static JsonNode Layer(JsonNode json, string name) =>
        json["levels"]![0]!["layerInstances"]!.AsArray().Single(l => (string)l!["__identifier"]! == name)!;

    /// <summary>The server embeds the compiled map. If this fails, run scripts/build-content.sh and commit the .rmap.</summary>
    [Fact]
    public void TheEmbeddedMapIsWhatForgeMakesFromTheLevel()
    {
        var map = new TileMap(MapFile.Read(Import(File.ReadAllBytes(Source))));
        Assert.Equal(map.ContentHash, SandboxMap.Map.ContentHash);
        Assert.Equal((40, 22, 2, 32), (map.Width, map.Height, map.Floors, map.TileSize));
    }

    [Fact]
    public void RowsRunFromTheTopInLdtkAndFromTheSouthInTheEngine()
    {
        // In the file the north flight (which climbs south) comes first; in the engine it has the higher y.
        var map = SandboxMap.Map;
        Assert.Equal(TileKind.StairsSouth, map[new TileCoord(33, map.Height - 1 - 4, 0)]);
        Assert.Equal(TileKind.StairsNorth, map[new TileCoord(33, map.Height - 1 - 17, 0)]);
        Assert.Equal(TileKind.Ground, map[new TileCoord(33, 8, 1)]);
    }

    [Fact]
    public void MistakesInTheProjectAreExplained()
    {
        Assert.Contains("no floors", Refused(j => { Layer(j, "Floor0")["__identifier"] = "Ground"; Layer(j, "Floor1")["__identifier"] = "Up"; }));
        Assert.Contains("without gaps", Refused(j => { Layer(j, "Floor1")["__identifier"] = "Floor2"; Layer(j, "Floor0")["__identifier"] = null; }));
        Assert.Contains("without gaps", Refused(j => Layer(j, "Floor1")["__identifier"] = "Floor2"));
        Assert.Contains("both floor 0", Refused(j => Layer(j, "Floor1")["__identifier"] = "floor_0"));
        Assert.Contains("different grid", Refused(j => Layer(j, "Floor1")["__gridSize"] = 16));
        Assert.Contains("pixel offset", Refused(j => Layer(j, "Floor1")["__pxTotalOffsetX"] = 3));
        Assert.Contains("cells", Refused(j => Layer(j, "Floor1")["intGridCsv"]!.AsArray().RemoveAt(0)));
        Assert.Contains("value 42", Refused(j => Layer(j, "Floor0")["intGridCsv"]![0] = 42));
        Assert.Contains("'Lava'", Refused(j => j["defs"]!["layers"]![1]!["intGridValues"]![0]!["identifier"] = "Lava"));
        Assert.Contains("separate files", Refused(j => j["externalLevels"] = true));
        Assert.Contains("no level named 'Nope'", Refused(_ => { }, ("level", "Nope")));
        Assert.Contains("not a readable LDtk project", Refused(j => j.AsObject().Remove("defs")));
        Assert.Contains("not a readable LDtk project", Assert.Throws<InvalidDataException>(() => Import("{"u8.ToArray())).Message);
        Assert.Contains("at the top", Refused(j => { for (var i = 0; i < 880; i++) if ((int)Layer(j, "Floor1")["intGridCsv"]![i]! != 0) Layer(j, "Floor1")["intGridCsv"]![i] = 0; }));
    }

    [Fact]
    public void ALevelIsPickedByNameWhenThereAreSeveral()
    {
        var json = JsonNode.Parse(File.ReadAllBytes(Source))!;
        var second = json["levels"]![0]!.DeepClone();
        second["identifier"] = "Other";
        json["levels"]!.AsArray().Add(second);
        var bytes = Encoding.UTF8.GetBytes(json.ToJsonString());
        Assert.Contains("Crossing, Other", Assert.Throws<InvalidDataException>(() => Import(bytes)).Message);
        Assert.NotEmpty(Import(bytes, ("level", "Other")));
    }
}
