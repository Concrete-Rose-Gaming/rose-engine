using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Geometry;
using Rose.Render;

namespace CaravanWars;

/// <summary>A unit's model in two parts: the cloth and paint that take the faction's colour, and everything that keeps its own.</summary>
internal readonly record struct Figure(Handle<Mesh> Painted, Handle<Mesh> Other);

/// <summary>A model for every unit, in metres, facing north.</summary>
internal static class UnitFigures
{
    private static readonly Vector4 Dark = new(0.22f, 0.18f, 0.17f, 1), Black = new(0.09f, 0.08f, 0.08f, 1), Green = new(0.10f, 0.55f, 0.22f, 1), Steel = new(0.46f, 0.47f, 0.48f, 1), Olive = new(0.36f, 0.38f, 0.26f, 1),
        Tan = new(0.72f, 0.60f, 0.40f, 1), Brown = new(0.42f, 0.29f, 0.19f, 1), Red = new(0.80f, 0.13f, 0.11f, 1), Glass = new(0.42f, 0.58f, 0.66f, 1), Pale = new(0.95f, 0.93f, 0.88f, 1);

    public static Figure[] BuildAll(MeshBatch meshes) => Enum.GetValues<UnitKind>().Select(k => Build(k) is var (painted, rest) ? new Figure(meshes.Create(painted, $"{k} paint"), meshes.Create(rest, $"{k}")) : default).ToArray();

    /// <param name="all">Colours the whole of it, for wrecks.</param>
    public static void Draw(MeshBatch meshes, Figure figure, in Matrix4x4 world, Vector4 tint, Vector4? all = null)
    {
        meshes.Draw(figure.Painted, world, all ?? tint);
        meshes.Draw(figure.Other, world, all);
    }

    private static (MeshData Painted, MeshData Other) Build(UnitKind kind)
    {
        var (b, t) = (new MeshBuilder(), new MeshBuilder());
        void Hat(float brim, float crown, Vector4 color) { Works.Round(b, 0, 0, brim, 1.74f, 1.80f, color); Works.Round(b, 0, 0, crown, 1.80f, 1.98f, color); }
        switch (kind)
        {
            case UnitKind.Militia: Person(b, t, 0.55f); break;
            case UnitKind.Rangers: Person(b, t, 0.75f); Hat(0.36f, 0.2f, Dark); break;
            case UnitKind.BlockGuard: // dark caps, and an armband in red, black and green
                Person(b, t, 0.5f);
                Works.Box(b, 0, 0.05f, 0.18f, 0.22f, 1.72f, 1.86f, Dark);
                foreach (var (low, color) in new[] { (1.30f, Red), (1.22f, Black), (1.14f, Green) }) Works.Box(b, -0.36f, 0, 0.05f, 0.21f, low, low + 0.08f, color);
                break;
            case UnitKind.BluffGuard: // helmet, vest and a steel shield
                Person(b, t, 0.65f);
                Works.Round(b, 0, 0, 0.24f, 1.66f, 1.92f, Steel);
                Works.Box(b, 0, 0, 0.30f, 0.23f, 0.85f, 1.36f, Dark);
                Works.Box(b, -0.30f, 0.30f, 0.26f, 0.05f, 0.40f, 1.45f, Steel);
                break;
            case UnitKind.Regulars: // helmet, vest and pack
                Person(b, t, 0.7f, Olive);
                Works.Round(b, 0, 0, 0.25f, 1.66f, 1.92f, Olive);
                Works.Box(b, 0, -0.32f, 0.26f, 0.14f, 0.85f, 1.45f, Olive);
                break;
            case UnitKind.Commandos:
                Person(b, t, 0.95f, Dark);
                Works.Box(t, 0.05f, 0, 0.22f, 0.2f, 1.72f, 1.84f, Vector4.One);
                break;
            case UnitKind.RedGuards: // red cap and armband
                Person(b, t, 0.55f, Brown);
                Works.Box(b, 0, 0.04f, 0.19f, 0.23f, 1.72f, 1.88f, Red);
                Works.Box(b, -0.36f, 0, 0.05f, 0.21f, 1.15f, 1.32f, Red);
                break;
            case UnitKind.Partisans:
                Person(b, t, 0.62f, Brown);
                Hat(0.26f, 0.22f, Olive);
                Works.Box(b, -0.36f, -0.1f, 0.10f, 0.2f, 0.75f, 1.05f, Tan);
                break;
            case UnitKind.Mountaineers: // broad hat, long rifle, blanket roll
                Person(b, t, 1.0f, Brown);
                Hat(0.40f, 0.22f, Brown);
                Works.Box(b, 0, -0.28f, 0.34f, 0.1f, 1.2f, 1.42f, Tan);
                break;
            case UnitKind.Faithful: // white tabard with a red cross
                Person(b, t, 0.55f);
                Works.Box(b, 0, 0, 0.30f, 0.23f, 0.60f, 1.38f, Pale);
                Works.Box(b, 0, 0, 0.06f, 0.25f, 0.70f, 1.32f, Red);
                Works.Box(b, 0, 0, 0.20f, 0.25f, 1.05f, 1.17f, Red);
                break;
            case UnitKind.Troopers: // campaign hat and riot shield
                Person(b, t, 0.55f, new(0.42f, 0.39f, 0.32f, 1));
                Hat(0.36f, 0.19f, new(0.48f, 0.43f, 0.33f, 1));
                Works.Box(b, -0.28f, 0.36f, 0.27f, 0.04f, 0.35f, 1.50f, Glass);
                break;
            case UnitKind.Trucks: Truck(b, t); break;
            case UnitKind.ArmoredCars: ArmoredCar(b, t); break;
            case UnitKind.Tanks: Tank(b, t); break;
            case UnitKind.Choppers: Chopper(b, t); break;
            case UnitKind.Gunships: Gunship(b, t); break;
            case UnitKind.CropDusters: Plane(b, t); break;
            // Drones are drawn about half as big again as life, or nobody would see them.
            case UnitKind.ScoutQuads: Quad(b, t, 0.9f); Works.Round(b, 0, 0.32f, 0.13f, -0.08f, 0.14f, Glass); break;
            case UnitKind.GrenadeQuads: Quad(b, t, 1.0f); foreach (var x in new[] { -0.14f, 0.14f }) Works.Round(b, x, 0, 0.1f, -0.38f, -0.12f, Olive); break;
            case UnitKind.TurretDrones:
                Quad(b, t, 1.5f);
                Works.Box(b, 0, 0, 0.22f, 0.3f, -0.42f, -0.12f, Dark); // the turret, slung underneath
                Works.Box(b, 0, 0.62f, 0.05f, 0.42f, -0.32f, -0.22f, Black);
                break;
            case UnitKind.SuicideDrones: // a dart with a delta wing and a red warhead
                Works.Box(t, 0, 0, 0.16f, 1.1f, 0, 0.26f, Vector4.One);
                Works.Box(b, 0, 1.2f, 0.12f, 0.14f, 0.02f, 0.24f, Red);
                foreach (var (z, half) in new[] { (-0.7f, 1.05f), (-0.3f, 0.75f), (0.1f, 0.42f) }) Works.Box(t, 0, z, half, 0.2f, 0.08f, 0.13f, Vector4.One);
                foreach (var x in new[] { -1.0f, 1.0f }) Works.Box(b, x, -0.75f, 0.03f, 0.18f, 0.13f, 0.42f, Dark);
                break;
            case UnitKind.BomberDrones: // a long thin wing, twin booms, bombs underneath
                Works.Box(t, 0, 0.2f, 0.22f, 1.3f, 0, 0.36f, Vector4.One);
                Works.Box(t, 0, 0.3f, 2.6f, 0.28f, 0.24f, 0.32f, Vector4.One);
                foreach (var x in new[] { -0.7f, 0.7f })
                {
                    Works.Box(b, x, -0.9f, 0.05f, 1.0f, 0.2f, 0.3f, Steel);
                    Works.Round(b, x, 0.2f, 0.1f, -0.24f, 0.2f, Olive);
                }
                Works.Box(t, 0, -1.85f, 0.75f, 0.14f, 0.22f, 0.28f, Vector4.One);
                Works.Box(b, 0, 1.5f, 0.12f, 0.2f, 0.12f, 0.3f, Glass);
                break;
            case UnitKind.RobotDogs: // four legs, a body, and a gun on its back
                foreach (var x in new[] { -0.28f, 0.28f }) foreach (var z in new[] { -0.55f, 0.55f }) Works.Box(b, x, z, 0.07f, 0.08f, 0, 0.62f, Black);
                Works.Box(t, 0, 0, 0.34f, 0.78f, 0.58f, 0.92f, Vector4.One);
                Works.Box(b, 0, 0.88f, 0.2f, 0.16f, 0.66f, 0.88f, Dark); // the head, all sensors
                Works.Box(b, 0, 0.98f, 0.14f, 0.04f, 0.72f, 0.8f, Glass);
                Works.Box(b, 0, -0.05f, 0.2f, 0.26f, 0.92f, 1.12f, Steel); // the turret
                Works.Box(b, 0, 0.55f, 0.04f, 0.45f, 1.0f, 1.07f, Black);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "No model for it");
        }
        return (t.Build(), b.Build());
    }

    /// <summary>The face, drawn apart: people do not all look alike.</summary>
    public static Handle<Mesh> BuildFace(MeshBatch meshes)
    {
        var b = new MeshBuilder();
        Works.Box(b, 0, 0, 0.16f, 0.16f, 1.42f, 1.78f, Vector4.One);
        return meshes.Create(b.Build(), "face");
    }

    private static readonly Vector4[] Tones = [new(0.31f, 0.20f, 0.14f, 1), new(0.42f, 0.28f, 0.19f, 1), new(0.53f, 0.36f, 0.25f, 1), new(0.72f, 0.53f, 0.38f, 1), new(0.86f, 0.67f, 0.52f, 1), new(0.93f, 0.76f, 0.62f, 1)];

    /// <summary>Everyone's own skin tone. Memphis is a mostly Black city and so is its army; the others are mixed, the Neo-Confederacy hardly at all.</summary>
    /// <param name="chance">0 to 1, always the same for one person.</param>
    public static Vector4 ToneOf(Faction f, float chance)
    {
        var black = f.Id switch { "memphis" => 0.80f, "knoxville" => 0.03f, _ => 0.30f };
        return chance < black ? Tones[(int)(chance / black * 2.999f)] : Tones[3 + (int)((chance - black) / (1.0001f - black) * 2.999f)];
    }

    /// <summary>1.8 m tall, rifle at the shoulder.</summary>
    private static void Person(MeshBuilder b, MeshBuilder t, float rifle, Vector4? legs = null)
    {
        foreach (var x in new[] { -0.16f, 0.16f }) Works.Box(b, x, 0, 0.12f, 0.14f, 0, 0.75f, legs ?? Dark);
        Works.Box(t, 0, 0, 0.34f, 0.2f, 0.75f, 1.42f, Vector4.One);
        Works.Box(b, 0.2f, 0.2f + rifle * 0.7f, 0.05f, rifle, 1.22f, 1.34f, Dark);
    }

    private static void Truck(MeshBuilder b, MeshBuilder t)
    {
        foreach (var x in new[] { -1.05f, 1.05f }) foreach (var z in new[] { -1.5f, 1.5f }) Works.Box(b, x, z, 0.22f, 0.5f, 0, 1f, Dark);
        Works.Box(t, 0, 0, 1.05f, 2.6f, 0.55f, 1.15f, Vector4.One);
        Works.Box(t, 0, 0.7f, 1.0f, 0.75f, 1.15f, 2.2f, Vector4.One);
        Works.Box(b, 0, 1.46f, 0.85f, 0.03f, 1.5f, 2.05f, Glass);
        Works.Box(b, 0, -1.3f, 0.2f, 0.2f, 1.15f, 2.5f, Dark);
        Works.Box(b, 0, -0.3f, 0.12f, 1.5f, 2.5f, 2.75f, Dark);
    }

    private static void ArmoredCar(MeshBuilder b, MeshBuilder t)
    {
        foreach (var x in new[] { -1.25f, 1.25f }) foreach (var z in new[] { -1.8f, 0f, 1.8f }) Works.Box(b, x, z, 0.24f, 0.55f, 0, 1.1f, Dark);
        Works.Box(b, 0, 0, 1.2f, 2.9f, 0.7f, 1.6f, Olive);
        Works.Box(t, 0, -0.3f, 1.02f, 2.1f, 1.6f, 2.0f, Vector4.One);
        Works.Box(b, 0, 2.2f, 0.8f, 0.05f, 1.6f, 1.85f, Glass);
        Works.Round(b, 0, -0.2f, 0.75f, 2.0f, 2.65f, Olive);
        Works.Box(b, 0, 1.4f, 0.11f, 1.5f, 2.25f, 2.45f, Dark);
    }

    private static void Tank(MeshBuilder b, MeshBuilder t)
    {
        foreach (var x in new[] { -1.45f, 1.45f }) Works.Box(b, x, 0, 0.33f, 3.7f, 0, 0.95f, Dark); // tracks
        Works.Box(b, 0, 0, 1.75f, 3.9f, 0.45f, 1.6f, Tan);
        Works.Box(t, 0, -0.2f, 1.6f, 2.2f, 1.6f, 2.35f, Vector4.One);
        Works.Box(b, 0, 3.6f, 0.1f, 2.6f, 1.85f, 2.05f, Dark); // the gun
    }

    /// <summary>The height is measured from the skids. The rotor is drawn apart, because it turns.</summary>
    private static void Chopper(MeshBuilder b, MeshBuilder t)
    {
        foreach (var x in new[] { -0.95f, 0.95f })
        {
            Works.Box(b, x, 0.2f, 0.08f, 2.0f, 0, 0.14f, Dark);
            foreach (var z in new[] { -0.8f, 1.1f }) Works.Box(b, x * 0.85f, z, 0.07f, 0.07f, 0.14f, 0.75f, Dark);
        }
        Works.Box(t, 0, 0.1f, 1.05f, 1.9f, 0.7f, 2.4f, Vector4.One);
        Works.Box(b, 0, 2.3f, 0.85f, 0.5f, 0.8f, 2.0f, Glass);
        Works.Box(b, 0, 0.1f, 1.08f, 0.7f, 1.05f, 2.15f, Dark); // the open doors
        Works.Box(t, 0, -3.5f, 0.28f, 2.1f, 1.6f, 2.2f, Vector4.One);
        Works.Box(b, 0, -5.4f, 0.10f, 0.45f, 1.6f, 3.3f, Steel);
        Works.Box(b, 0.25f, -5.5f, 0.05f, 0.8f, 2.7f, 2.85f, Dark);
        Works.Box(b, 0, -0.2f, 0.5f, 0.9f, 2.4f, 2.8f, Steel);
        Works.Round(b, 0, 0, 0.14f, 2.8f, 3.2f, Dark);
        foreach (var x in new[] { -1.3f, 1.3f }) Works.Box(b, x, 0.6f, 0.07f, 0.7f, 1.2f, 1.35f, Dark);
    }

    private static void Gunship(MeshBuilder b, MeshBuilder t)
    {
        foreach (var x in new[] { -0.9f, 0.9f }) Works.Box(b, x, 0.9f, 0.12f, 0.3f, 0, 0.8f, Dark);
        Works.Box(b, 0, 0, 0.7f, 2.2f, 0.7f, 2.1f, Olive);
        Works.Box(b, 0, 2.7f, 0.5f, 0.7f, 0.8f, 1.6f, Olive);
        Works.Box(b, 0, 2.0f, 0.5f, 0.6f, 1.6f, 2.2f, Glass);
        Works.Box(b, 0, 0.9f, 0.52f, 0.6f, 2.1f, 2.7f, Glass);
        Works.Box(t, 0, -0.5f, 0.72f, 0.9f, 2.1f, 2.7f, Vector4.One);
        Works.Box(t, 0, -0.1f, 2.2f, 0.45f, 1.3f, 1.45f, Vector4.One); // stub wings, with rockets under them
        foreach (var x in new[] { -1.9f, -1.2f, 1.2f, 1.9f }) Works.Box(b, x, 0.1f, 0.2f, 0.8f, 0.95f, 1.3f, Dark);
        Works.Box(b, 0, -3.9f, 0.24f, 2.2f, 1.5f, 2.1f, Olive);
        Works.Box(t, 0, -5.9f, 0.10f, 0.5f, 1.5f, 3.5f, Vector4.One);
        Works.Box(b, 0.25f, -6.0f, 0.05f, 0.9f, 2.9f, 3.05f, Dark);
        Works.Round(b, 0, 0, 0.16f, 2.7f, 3.2f, Dark);
        Works.Box(b, 0, 3.1f, 0.08f, 0.8f, 0.5f, 0.7f, Dark);
    }

    /// <summary>A quadcopter: a body in the side's colour, four arms, and a motor at the end of each. <paramref name="span"/> is arm to arm.</summary>
    private static void Quad(MeshBuilder b, MeshBuilder t, float span)
    {
        Works.Box(t, 0, 0, span * 0.2f, span * 0.28f, -0.1f, 0.16f, Vector4.One);
        foreach (var (x, z) in Corners(span))
        {
            Works.Box(b, x / 2, z / 2, MathF.Max(0.04f, MathF.Abs(x) / 2), MathF.Max(0.04f, MathF.Abs(z) / 2), 0.02f, 0.08f, Dark);
            Works.Round(b, x, z, 0.07f * span, 0.02f, 0.18f, Black);
        }
    }

    /// <summary>Where a quadcopter's motors are.</summary>
    private static (float X, float Z)[] Corners(float span) => [(-span * 0.5f, -span * 0.5f), (span * 0.5f, -span * 0.5f), (-span * 0.5f, span * 0.5f), (span * 0.5f, span * 0.5f)];

    private static float SpanOf(UnitKind kind) => kind switch { UnitKind.ScoutQuads => 0.9f, UnitKind.GrenadeQuads => 1.0f, _ => 1.5f };

    private static void Plane(MeshBuilder b, MeshBuilder t)
    {
        var yellow = new Vector4(0.95f, 0.76f, 0.22f, 1);
        Works.Box(b, 0, 0, 0.5f, 2.6f, 0.8f, 1.9f, yellow);
        Works.Box(b, 0, 2.9f, 0.42f, 0.35f, 0.95f, 1.75f, Dark);
        Works.Box(b, 0, -3.4f, 0.22f, 0.9f, 1.2f, 1.7f, yellow);
        Works.Box(b, 0, 0.6f, 5.0f, 0.75f, 0.8f, 0.98f, yellow);
        foreach (var x in new[] { -4.2f, 4.2f }) Works.Box(t, x, 0.6f, 0.8f, 0.77f, 0.79f, 1.0f, Vector4.One);
        Works.Box(b, 0, -0.5f, 0.38f, 0.6f, 1.9f, 2.4f, Glass);
        Works.Box(t, 0, -3.9f, 1.7f, 0.4f, 1.45f, 1.58f, Vector4.One);
        Works.Box(t, 0, -4.0f, 0.07f, 0.4f, 1.58f, 2.8f, Vector4.One);
        foreach (var x in new[] { -1.0f, 1.0f }) Works.Box(b, x, 1.2f, 0.12f, 0.35f, 0, 0.8f, Dark);
    }

    /// <summary>Two blades, four and a half metres each.</summary>
    public static Handle<Mesh> BuildRotor(MeshBatch meshes)
    {
        var b = new MeshBuilder();
        Works.Box(b, 0, 0, 4.6f, 0.16f, 0, 0.07f, Dark);
        Works.Box(b, 0, 0, 0.16f, 4.6f, 0, 0.07f, Dark);
        Works.Round(b, 0, 0, 0.3f, -0.1f, 0.2f, Steel);
        return meshes.Create(b.Build(), "rotor");
    }

    /// <summary>An aircraft with everything that turns on it.</summary>
    /// <param name="world">Where the model goes, scale included.</param>
    public static void DrawAircraft(MeshBatch meshes, Figure[] figures, Handle<Mesh> rotor, UnitKind kind, in Matrix4x4 world, Vector4 tint, float time)
    {
        Draw(meshes, figures[(int)kind], world, tint);
        if (kind is UnitKind.ScoutQuads or UnitKind.GrenadeQuads or UnitKind.TurretDrones)
        {
            // Four little rotors, a blur at the end of each arm.
            var span = SpanOf(kind);
            foreach (var (x, z) in Corners(span))
                meshes.Draw(rotor, Matrix4x4.CreateScale(0.06f * span) * Matrix4x4.CreateRotationY(time * 41 + x) * Matrix4x4.CreateTranslation(x, 0.2f, z) * world);
        }
        else if (kind is UnitKind.SuicideDrones or UnitKind.BomberDrones)
            meshes.Draw(rotor, Matrix4x4.CreateScale(kind == UnitKind.BomberDrones ? 0.12f : 0.08f) * Matrix4x4.CreateRotationY(time * 31) * Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, 0.18f, kind == UnitKind.BomberDrones ? -1.4f : -1.15f) * world);
        else if (kind == UnitKind.CropDusters)
            meshes.Draw(rotor, Matrix4x4.CreateScale(0.36f) * Matrix4x4.CreateRotationY(time * 31) * Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, 1.35f, 3.35f) * world);
        else meshes.Draw(rotor, Matrix4x4.CreateRotationY(time * 23) * Matrix4x4.CreateTranslation(0, 3.2f, 0) * world);
    }
}
