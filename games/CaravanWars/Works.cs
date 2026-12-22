using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Geometry;
using Rose.Render;

namespace CaravanWars;

/// <summary>Small models for the map's markers, a few km across so they read from far off.</summary>
internal static class Works
{
    private static readonly Vector4 Concrete = new(0.87f, 0.85f, 0.80f, 1), Steel = new(0.50f, 0.53f, 0.57f, 1), Rust = new(0.72f, 0.36f, 0.22f, 1),
        Hot = new(0.95f, 0.45f, 0.18f, 1), Glass = new(0.45f, 0.75f, 0.80f, 1), Wood = new(0.55f, 0.35f, 0.20f, 1);

    public static Dictionary<SiteKind, Handle<Mesh>> BuildAll(MeshBatch meshes) =>
        Enum.GetValues<SiteKind>().ToDictionary(k => k, k => meshes.Create(Build(k), k.ToString()));

    private static MeshData Build(SiteKind kind)
    {
        var b = new MeshBuilder();
        switch (kind)
        {
            case SiteKind.Bridge:
                Box(b, 0, 0, 5f, 0.7f, 1.2f, 1.9f, Steel);
                foreach (var x in new[] { -2.2f, 2.2f }) Box(b, x, 0, 0.4f, 1.0f, 0, 5.5f, Rust);
                break;
            case SiteKind.Dam:
                Box(b, 0, 0, 4.2f, 0.9f, 0, 3.2f, Concrete);
                foreach (var x in new[] { -2.4f, 0f, 2.4f }) Box(b, x, -1.1f, 0.5f, 0.5f, 0, 2.2f, RiverBlue);
                break;
            case SiteKind.Nuclear:
                Round(b, -2f, 0, 1.8f, 0, 5f, Concrete);
                Round(b, 2.2f, 0.4f, 1.8f, 0, 5f, Concrete);
                Round(b, -2f, 0, 1.2f, 5f, 5.3f, Hot);
                Round(b, 2.2f, 0.4f, 1.2f, 5f, 5.3f, Hot);
                break;
            case SiteKind.Refinery:
                Round(b, -2.4f, -0.6f, 1.5f, 0, 2.2f, Rust);
                Round(b, 1.0f, -1.0f, 1.5f, 0, 2.2f, Rust);
                Box(b, 2.6f, 1.4f, 0.4f, 0.4f, 0, 6.5f, Steel);
                Round(b, 2.6f, 1.4f, 0.6f, 6.5f, 7.6f, Hot);
                break;
            case SiteKind.Research:
                Box(b, 0, 0, 2.8f, 2.0f, 0, 1.4f, Concrete);
                b.AddCone(new Vector3(0, 1.4f, 0), 1.8f, 2.6f, 8, Glass, Vector4.One);
                break;
            case SiteKind.Distillery:
                Round(b, -1.3f, 0, 1.3f, 0, 2.8f, Wood);
                Round(b, 1.5f, 0.2f, 1.3f, 0, 2.8f, Wood);
                b.AddCone(new Vector3(0.1f, 2.0f, 1.2f), 1.2f, 3f, 8, Rust, Rust);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "No model for it");
        }
        return b.Build();
    }

    public static Dictionary<BuildingKind, Handle<Mesh>> BuildBuildings(MeshBatch meshes) =>
        Enum.GetValues<BuildingKind>().ToDictionary(k => k, k => meshes.Create(Build(k), k.ToString()));

    private static MeshData Build(BuildingKind kind)
    {
        var b = new MeshBuilder();
        var crop = new Vector4(0.45f, 0.62f, 0.25f, 1);
        var soil = new Vector4(0.50f, 0.36f, 0.24f, 1);
        var canvas = new Vector4(0.48f, 0.50f, 0.36f, 1);
        switch (kind)
        {
            case BuildingKind.Farm:
                for (var i = 0; i < 5; i++) Box(b, -0.6f, -2f + i, 2.2f, 0.36f, 0, 0.35f, i % 2 == 0 ? crop : soil);
                Box(b, 2.4f, 0.8f, 0.7f, 1.0f, 0, 1.6f, Rust);
                break;
            case BuildingKind.Scrapyard:
                b.AddCone(new Vector3(-1f, 0, 0), 1.6f, 1.6f, 7, Steel, Rust);
                b.AddCone(new Vector3(1.3f, 0, 0.8f), 1.2f, 1.2f, 6, Rust, Steel, 0.4f);
                Box(b, 1.2f, -1.5f, 0.9f, 0.5f, 0, 0.8f, Steel);
                break;
            case BuildingKind.Still:
                Round(b, -0.8f, 0, 1.0f, 0, 2.4f, Wood);
                Round(b, 1.4f, 0, 0.7f, 0, 1.6f, Rust);
                Box(b, 0.4f, 0, 0.9f, 0.14f, 1.2f, 1.5f, Steel);
                break;
            case BuildingKind.Barracks:
                Box(b, 0, -1.0f, 2.4f, 0.7f, 0, 1.4f, canvas);
                Box(b, 0, 1.0f, 2.4f, 0.7f, 0, 1.4f, canvas);
                break;
            case BuildingKind.RadioTower:
                Box(b, 0, 0, 1.0f, 1.0f, 0, 0.8f, Concrete);
                Box(b, 0, 0, 0.22f, 0.22f, 0.8f, 8f, Steel);
                Box(b, 0, 0, 0.9f, 0.12f, 6.2f, 6.5f, Steel);
                Box(b, 0, 0, 0.35f, 0.35f, 8f, 8.6f, Hot);
                break;
            case BuildingKind.Fort:
                foreach (var (x, z, hx, hz) in new[] { (0f, 2f, 2.3f, 0.3f), (0f, -2f, 2.3f, 0.3f), (2f, 0f, 0.3f, 2f), (-2f, 0f, 0.3f, 2f) }) Box(b, x, z, hx, hz, 0, 1.5f, Concrete);
                foreach (var x in new[] { -2f, 2f }) foreach (var z in new[] { -2f, 2f }) Box(b, x, z, 0.6f, 0.6f, 0, 2.4f, Concrete);
                break;
            case BuildingKind.Workshop:
                Box(b, 0, 0, 2.2f, 1.4f, 0, 1.6f, Rust);
                foreach (var x in new[] { -1.4f, 0f, 1.4f }) Box(b, x, 0, 0.4f, 1.4f, 1.6f, 2.3f, Glass);
                Round(b, 1.8f, -1.0f, 0.35f, 1.6f, 4.2f, Steel);
                break;
            case BuildingKind.TradingPost:
                foreach (var (x, cloth) in new[] { (-1.8f, Hot), (0f, Vector4.One), (1.8f, Glass) })
                {
                    Box(b, x, 0, 0.7f, 0.9f, 0, 0.8f, Wood);
                    Box(b, x, 0, 0.85f, 1.1f, 1.5f, 1.8f, cloth);
                }
                break;
            case BuildingKind.Airfield:
                Box(b, -0.4f, 0, 0.75f, 3.0f, 0, 0.12f, new(0.36f, 0.34f, 0.34f, 1));
                for (var i = 0; i < 5; i++) Box(b, -0.4f, -2.4f + i * 1.2f, 0.07f, 0.3f, 0.12f, 0.15f, Vector4.One);
                Box(b, 1.6f, -1.2f, 0.95f, 1.1f, 0, 1.3f, Steel);
                Box(b, 1.6f, -1.2f, 0.65f, 1.14f, 1.3f, 1.7f, Steel);
                Box(b, 1.5f, 1.3f, 0.35f, 0.35f, 0, 2.2f, Concrete);
                Box(b, 1.5f, 1.3f, 0.55f, 0.55f, 2.2f, 2.8f, Glass);
                break;
            case BuildingKind.DroneWorks: // a workshop with a launch pad and a drone on it
                Box(b, -0.6f, 0, 1.2f, 1.4f, 0, 1.4f, Concrete);
                Box(b, -0.6f, 0, 1.3f, 1.5f, 1.4f, 1.55f, Steel);
                Box(b, 1.7f, 0, 0.8f, 0.8f, 0, 0.1f, new(0.36f, 0.34f, 0.34f, 1));
                Box(b, 1.7f, 0, 0.3f, 0.3f, 0.1f, 0.35f, new(0.80f, 0.13f, 0.11f, 1));
                foreach (var (x, z) in new[] { (1.35f, -0.35f), (2.05f, -0.35f), (1.35f, 0.35f), (2.05f, 0.35f) }) Box(b, x, z, 0.16f, 0.16f, 0.3f, 0.36f, Steel);
                Box(b, -0.6f, 1.2f, 0.08f, 0.08f, 1.55f, 2.8f, Steel); // antenna
                break;
            default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "No model for it");
        }
        return b.Build();
    }

    private static Vector4 RiverBlue => MapView.RiverColor;

    internal static void Box(MeshBuilder b, float x, float z, float halfX, float halfZ, float bottom, float top, Vector4 color) =>
        b.AddPrism([[new(x - halfX, z - halfZ), new(x + halfX, z - halfZ), new(x + halfX, z + halfZ), new(x - halfX, z + halfZ)]], bottom, top, color, color, color * new Vector4(0.8f, 0.8f, 0.8f, 1));

    internal static void Round(MeshBuilder b, float x, float z, float radius, float bottom, float top, Vector4 color) =>
        b.AddPrism([Circle(x, z, radius, 10)], bottom, top, color, color, color * new Vector4(0.8f, 0.8f, 0.8f, 1));

    internal static Vector2[] Circle(float x, float z, float radius, int sides) =>
        Enumerable.Range(0, sides).Select(i => new Vector2(x + MathF.Cos(i * MathF.Tau / sides) * radius, z + MathF.Sin(i * MathF.Tau / sides) * radius)).ToArray();

    public static Handle<Mesh> BuildDot(MeshBatch meshes)
    {
        var b = new MeshBuilder();
        b.AddPolygon([Circle(0, 0, 0.95f, 10)], 0, Vector4.One);
        return meshes.Create(b.Build(), "trail dot");
    }

    /// <summary>A family on foot with a handcart, heading north. The cart's load takes the tint.</summary>
    public static Handle<Mesh> BuildWalkers(MeshBatch meshes)
    {
        var b = new MeshBuilder();
        var coat = new Vector4(0.24f, 0.19f, 0.18f, 1);
        foreach (var (x, z, tall) in new[] { (-0.9f, 1.3f, 2.2f), (0.7f, 1.7f, 2.0f), (1.3f, 0.1f, 1.4f) })
        {
            b.AddCone(new Vector3(x, 0, z), 0.55f, tall, 6, coat, Vector4.One);
            Round(b, x, z, 0.36f, tall - 0.3f, tall + 0.35f, new(0.93f, 0.78f, 0.62f, 1));
        }
        Box(b, -0.2f, -1.3f, 0.9f, 1.1f, 0.4f, 1.5f, Vector4.One);
        return meshes.Create(b.Build(), "walkers");
    }

    /// <summary>A trader's truck, pointing north. Its load takes the colour of the goods.</summary>
    public static Handle<Mesh> BuildTruck(MeshBatch meshes)
    {
        var b = new MeshBuilder();
        var dark = new Vector4(0.16f, 0.13f, 0.12f, 1);
        Box(b, 0, 0, 1.0f, 2.0f, 0.3f, 0.8f, dark);
        Box(b, 0, -0.6f, 1.1f, 1.4f, 0.8f, 2.4f, Vector4.One);
        Box(b, 0, 1.5f, 0.9f, 0.5f, 0.8f, 1.8f, new(0.35f, 0.30f, 0.28f, 1));
        return meshes.Create(b.Build(), "truck");
    }

    /// <summary>Points north before it is turned.</summary>
    public static Handle<Mesh> BuildArrow(MeshBatch meshes)
    {
        var b = new MeshBuilder();
        b.AddPolygon([[new(0, 2.2f), new(-2.6f, -2.8f), new(0, -1.5f), new(2.6f, -2.8f)]], 0, Vector4.One);
        return meshes.Create(b.Build(), "trail arrow");
    }

    /// <summary>A war banner on a pole. White cloth takes the faction's tint.</summary>
    public static Handle<Mesh> BuildBanner(MeshBatch meshes)
    {
        var b = new MeshBuilder();
        Round(b, 0, 0, 2.0f, 0, 0.8f, new(0.85f, 0.85f, 0.85f, 1));
        Box(b, 0, 0, 0.25f, 0.25f, 0.8f, 10f, new(0.35f, 0.30f, 0.28f, 1));
        Box(b, 2.4f, 0, 2.3f, 0.18f, 5.6f, 9.6f, Vector4.One);
        return meshes.Create(b.Build(), "banner");
    }
}
