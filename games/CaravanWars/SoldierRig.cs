using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Geometry;
using Rose.Render;

namespace CaravanWars;

/// <summary>What a soldier is doing, for one frame. Phase runs once round for every two steps.</summary>
/// <param name="Stride">0 standing, 1 walking.</param>
/// <param name="Run">0 walking, 1 running.</param>
/// <param name="Crouch">0 standing, 1 on one knee.</param>
/// <param name="Aim">0 rifle held across the chest, 1 at the shoulder.</param>
/// <param name="Kick">The shot that was just fired, 0 to 1.</param>
/// <param name="Low">Rifle held low: running away.</param>
/// <param name="Fall">0 alive, 1 lying on the ground.</param>
/// <param name="Breath">Seconds, for the small movements of someone standing still; for the fallen, seconds since the fall.</param>
/// <param name="Walked">Metres walked so far (the soldier's own metres), for clips that keep the feet on the ground.</param>
internal readonly record struct Pose(float Phase, float Stride, float Run, float Crouch, float Aim, float Kick, float Low, float Fall, bool Forward, float Breath, float Walked = 0);

/// <summary>
/// A soldier with joints: legs and arms of two bones each, found by reaching for the feet and the rifle. In metres,
/// facing +z, feet on y = 0. The jacket and sleeves take the faction's colour, the face and hands the person's own.
/// </summary>
internal sealed class SoldierRig
{
    private const float Thigh = 0.42f, Shin = 0.42f, Upper = 0.30f, Fore = 0.29f, StandHip = 0.86f, KneelHip = 0.50f, Ankle = 0.075f;
    private static readonly Vector3 ShoulderL = new(-0.19f, 0.50f, 0), ShoulderR = new(0.19f, 0.50f, 0);

    private static readonly Vector4 Dark = new(0.17f, 0.14f, 0.13f, 1), Leather = new(0.30f, 0.21f, 0.14f, 1), Wood = new(0.46f, 0.30f, 0.17f, 1), Metal = new(0.24f, 0.24f, 0.25f, 1),
        Steel = new(0.50f, 0.51f, 0.52f, 1), Olive = new(0.33f, 0.36f, 0.24f, 1), Tan = new(0.70f, 0.58f, 0.40f, 1), Brown = new(0.36f, 0.25f, 0.17f, 1),
        Red = new(0.78f, 0.12f, 0.10f, 1), Black = new(0.08f, 0.07f, 0.07f, 1), Green = new(0.10f, 0.55f, 0.22f, 1), Pale = new(0.95f, 0.93f, 0.88f, 1),
        Glass = new(0.55f, 0.66f, 0.72f, 1), Gold = new(0.90f, 0.70f, 0.25f, 1), HairColor = new(0.13f, 0.09f, 0.07f, 1);

    private sealed record Kit(Handle<Mesh> Jacket, Handle<Mesh> Gear, Vector4 Trousers, Handle<Mesh> Rifle, float Length, Handle<Mesh>? Arm, Handle<Mesh>? Shield);

    private readonly MeshBatch _meshes;
    private readonly Handle<Mesh> _thigh, _shin, _boot, _upper, _fore, _hand, _head;
    private readonly Kit?[] _kits;

    public SoldierRig(MeshBatch meshes)
    {
        _meshes = meshes;
        Handle<Mesh> Make(Action<MeshBuilder> build, string name)
        {
            var b = new MeshBuilder();
            build(b);
            return meshes.Create(b.Build(), name);
        }
        _thigh = Make(b => { Works.Round(b, 0, 0, 0.088f, -0.21f, 0.02f, Vector4.One); Works.Round(b, 0, 0, 0.074f, -Thigh, -0.2f, Vector4.One); }, "thigh");
        _shin = Make(b => { Works.Round(b, 0, 0, 0.072f, -0.2f, 0.03f, Vector4.One); Works.Round(b, 0, 0, 0.058f, -Shin, -0.19f, Vector4.One); }, "shin");
        _boot = Make(b => { Works.Box(b, 0, 0.055f, 0.048f, 0.115f, -Ankle, 0.0f, Dark); Works.Round(b, 0, 0, 0.06f, -0.02f, 0.09f, Dark); }, "boot");
        _upper = Make(b => { Works.Round(b, 0, 0, 0.064f, -0.16f, 0.04f, Vector4.One); Works.Round(b, 0, 0, 0.056f, -Upper, -0.15f, Vector4.One); }, "upper arm");
        _fore = Make(b => { Works.Round(b, 0, 0, 0.052f, -0.2f, 0.02f, Vector4.One); Works.Round(b, 0, 0, 0.056f, -Fore, -0.2f, Vector4.One * 0.85f); }, "forearm");
        _hand = Make(b => Works.Box(b, 0, 0.0f, 0.034f, 0.045f, -0.095f, 0.0f, Vector4.One), "hand");
        _head = Make(b =>
        {
            Works.Round(b, 0, 0, 0.05f, 0.54f, 0.65f, Vector4.One);
            Ellipse(b, 0, 0.008f, 0.092f, 0.104f, 0.62f, 0.85f, Vector4.One);
            Works.Box(b, 0, 0.107f, 0.016f, 0.02f, 0.695f, 0.755f, Vector4.One);
            foreach (var x in new[] { -0.04f, 0.04f }) Works.Box(b, x, 0.106f, 0.017f, 0.006f, 0.762f, 0.782f, Black * 1.4f);
            foreach (var x in new[] { -0.094f, 0.094f }) Works.Box(b, x, 0.0f, 0.012f, 0.024f, 0.71f, 0.78f, Vector4.One * 0.92f);
            Works.Box(b, 0, 0.098f, 0.035f, 0.006f, 0.665f, 0.675f, new(0.45f, 0.30f, 0.27f, 1)); // mouth
        }, "head");
        _kits = Enum.GetValues<UnitKind>().Select(k => Rules.Of(k).IsVehicle ? null : Build(meshes, k)).ToArray();
    }

    private static void Ellipse(MeshBuilder b, float x, float z, float rx, float rz, float bottom, float top, Vector4 color)
    {
        var ring = Enumerable.Range(0, 12).Select(i => new Vector2(x + MathF.Cos(i * MathF.Tau / 12) * rx, z + MathF.Sin(i * MathF.Tau / 12) * rz)).ToArray();
        b.AddPrism([ring], bottom, top, color, color, color * new Vector4(0.82f, 0.82f, 0.82f, 1));
    }

    private static Kit Build(MeshBatch meshes, UnitKind kind)
    {
        var (jacket, gear, arm, shield) = (new MeshBuilder(), new MeshBuilder(), new MeshBuilder(), new MeshBuilder());
        // The jacket, in the frame of the hips.
        Ellipse(jacket, 0, 0, 0.165f, 0.106f, -0.07f, 0.28f, Vector4.One);
        Ellipse(jacket, 0, 0.004f, 0.19f, 0.122f, 0.27f, 0.50f, Vector4.One);
        Ellipse(jacket, 0, 0, 0.16f, 0.10f, 0.49f, 0.57f, Vector4.One);
        foreach (var x in new[] { -0.18f, 0.18f }) Works.Round(jacket, x, 0, 0.068f, 0.44f, 0.565f, Vector4.One);
        Works.Box(jacket, 0, 0.118f, 0.01f, 0.006f, 0.05f, 0.46f, Vector4.One * 0.75f); // the front seam
        Ellipse(gear, 0, 0, 0.172f, 0.112f, -0.02f, 0.035f, Leather); // belt
        Works.Box(gear, 0, 0.114f, 0.026f, 0.004f, -0.015f, 0.03f, Steel);

        void Hair() { Ellipse(gear, 0, -0.006f, 0.097f, 0.11f, 0.83f, 0.875f, HairColor); Works.Box(gear, 0, -0.072f, 0.088f, 0.04f, 0.72f, 0.845f, HairColor); }
        void Cap(Vector4 color, MeshBuilder on) { Ellipse(on, 0, -0.004f, 0.102f, 0.114f, 0.80f, 0.89f, color); Works.Box(on, 0, 0.15f, 0.085f, 0.055f, 0.80f, 0.818f, color); }
        void Boonie(Vector4 color) { Ellipse(gear, 0, 0, 0.17f, 0.17f, 0.82f, 0.835f, color); Ellipse(gear, 0, 0, 0.1f, 0.11f, 0.82f, 0.925f, color); }
        void Brim(Vector4 color, float tall) { Ellipse(gear, 0, 0, 0.21f, 0.21f, 0.82f, 0.836f, color); Ellipse(gear, 0, 0, 0.102f, 0.112f, 0.82f, tall, color); Ellipse(gear, 0, 0, 0.07f, 0.08f, tall, tall + 0.015f, color * 0.9f); }
        void Helmet(Vector4 color) { Ellipse(gear, 0, 0, 0.114f, 0.124f, 0.79f, 0.86f, color); Ellipse(gear, 0, 0, 0.088f, 0.098f, 0.86f, 0.9f, color); Ellipse(gear, 0, 0, 0.046f, 0.052f, 0.9f, 0.916f, color); }
        void Vest(Vector4 color) { Ellipse(gear, 0, 0, 0.2f, 0.13f, 0.15f, 0.47f, color); foreach (var x in new[] { -0.08f, 0f, 0.08f }) Works.Box(gear, x, 0.138f, 0.034f, 0.02f, 0.14f, 0.27f, color * 0.85f); }
        void Band(params Vector4[] colors)
        {
            for (var i = 0; i < colors.Length; i++) Works.Round(arm, 0, 0, 0.068f, -0.07f - (i + 1) * 0.035f, -0.07f - i * 0.035f, colors[i]);
        }

        var trousers = new Vector4(0.24f, 0.21f, 0.20f, 1);
        var (rifle, wood) = (0.55f, true);
        switch (kind)
        {
            case UnitKind.Militia: Hair(); break;
            case UnitKind.Rangers:
                (rifle, wood) = (0.75f, false);
                Boonie(Olive * 0.85f);
                Works.Box(gear, 0, 0.128f, 0.13f, 0.02f, 0.18f, 0.42f, Olive);
                trousers = Olive * 0.8f;
                break;
            case UnitKind.BlockGuard: // dark caps, and an armband in red, black and green
                rifle = 0.5f;
                Cap(Dark, gear);
                Band(Red, Black, Green);
                trousers = new(0.22f, 0.26f, 0.36f, 1);
                break;
            case UnitKind.BluffGuard: // helmet, vest and a steel shield
                (rifle, wood) = (0.65f, false);
                Helmet(Steel);
                Vest(Dark);
                Works.Box(shield, -0.05f, 0.11f, 0.25f, 0.018f, -0.55f, 0.35f, Steel);
                Works.Box(shield, -0.05f, 0.09f, 0.21f, 0.004f, -0.5f, 0.3f, Steel * 0.8f);
                trousers = new(0.26f, 0.27f, 0.29f, 1);
                break;
            case UnitKind.Regulars:
                (rifle, wood) = (0.7f, false);
                Helmet(Olive);
                Vest(Olive * 0.9f);
                Works.Box(gear, 0, -0.2f, 0.15f, 0.08f, 0.14f, 0.49f, Olive * 0.8f);
                trousers = Olive;
                break;
            case UnitKind.Commandos:
                (rifle, wood) = (0.95f, false);
                Ellipse(jacket, 0.02f, -0.01f, 0.112f, 0.118f, 0.82f, 0.875f, Vector4.One); // the beret
                Ellipse(gear, 0, 0.01f, 0.098f, 0.112f, 0.655f, 0.745f, Dark); // the face is covered
                Vest(Dark);
                trousers = Dark;
                break;
            case UnitKind.RedGuards:
                Cap(Red, gear);
                Band(Red, Red);
                trousers = Brown;
                break;
            case UnitKind.Partisans:
                rifle = 0.62f;
                Boonie(Olive);
                Works.Box(gear, -0.2f, 0.02f, 0.04f, 0.09f, -0.07f, 0.15f, Tan);
                trousers = Brown;
                break;
            case UnitKind.Mountaineers:
                rifle = 1.0f;
                Brim(Brown, 0.96f);
                Works.Box(gear, 0, -0.15f, 0.2f, 0.05f, 0.48f, 0.58f, Tan);
                trousers = Brown;
                break;
            case UnitKind.Faithful: // a white tabard with a red cross, front and back
                Hair();
                foreach (var side in new[] { 1, -1 })
                {
                    Works.Box(gear, 0, side * 0.128f, 0.16f, 0.012f, -0.02f, 0.5f, Pale);
                    Works.Box(gear, 0, side * 0.142f, 0.03f, 0.004f, 0.08f, 0.44f, Red);
                    Works.Box(gear, 0, side * 0.142f, 0.11f, 0.004f, 0.3f, 0.36f, Red);
                }
                break;
            case UnitKind.Troopers: // campaign hat, badge and riot shield
                Brim(new(0.50f, 0.44f, 0.33f, 1), 0.95f);
                Works.Box(gear, -0.09f, 0.125f, 0.025f, 0.005f, 0.38f, 0.43f, Gold);
                Works.Box(shield, -0.05f, 0.1f, 0.24f, 0.015f, -0.55f, 0.4f, Glass);
                trousers = new(0.36f, 0.34f, 0.30f, 1);
                (rifle, wood) = (0.55f, false);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "No uniform for it");
        }

        // The rifle, from the butt at z = 0 to the muzzle.
        var length = 0.62f + 0.5f * rifle;
        var r = new MeshBuilder();
        var (stock, body) = (wood ? Wood : Dark, Metal);
        Works.Box(r, 0, 0.11f, 0.022f, 0.11f, -0.07f, 0.02f, stock);
        Works.Box(r, 0, 0.24f, 0.018f, 0.025f, -0.11f, -0.02f, wood ? Wood : Dark);
        Works.Box(r, 0, 0.33f, 0.025f, 0.12f, -0.036f, 0.036f, body);
        var fore = (length - 0.45f) * 0.6f;
        Works.Box(r, 0, 0.45f + fore / 2, 0.027f, fore / 2, -0.04f, 0.022f, stock);
        Works.Box(r, 0, (0.45f + length) / 2, 0.011f, (length - 0.45f) / 2, -0.004f, 0.018f, body);
        if (!wood) Works.Box(r, 0, 0.37f, 0.017f, 0.032f, -0.14f, -0.03f, body);
        if (kind is UnitKind.Mountaineers or UnitKind.Commandos) Works.Box(r, 0, 0.36f, 0.018f, 0.1f, 0.05f, 0.085f, Black);
        Handle<Mesh>? Maybe(MeshBuilder b, string name) => b.VertexCount == 0 ? null : meshes.Create(b.Build(), name);
        return new Kit(meshes.Create(jacket.Build(), $"{kind} jacket"), meshes.Create(gear.Build(), $"{kind} gear"), trousers, meshes.Create(r.Build(), $"{kind} rifle"), length, Maybe(arm, $"{kind} armband"), Maybe(shield, $"{kind} shield"));
    }

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Two bones from a root towards a target, the joint bending towards the pole.</summary>
    private static (Vector3 Joint, Vector3 End) Reach(Vector3 root, Vector3 target, float a, float b, Vector3 pole)
    {
        var to = target - root;
        var d = to.Length();
        var n = d < 1e-4f ? -Vector3.UnitY : to / d;
        d = Math.Clamp(d, MathF.Abs(a - b) + 0.01f, a + b - 0.002f);
        var x = (a * a - b * b + d * d) / (2 * d);
        var h = MathF.Sqrt(Math.Max(0, a * a - x * x));
        var p = pole - n * Vector3.Dot(pole, n);
        p = p.LengthSquared() < 1e-6f ? Vector3.Normalize(Vector3.Cross(n, Vector3.UnitX)) : Vector3.Normalize(p);
        return (root + n * x + p * h, root + n * d);
    }

    /// <summary>A bone built along -y from its start, turned to run from one point to the other.</summary>
    private static Matrix4x4 Bone(Vector3 from, Vector3 to, Vector3 pole, Vector3? at = null)
    {
        var y = Vector3.Normalize(from - to);
        var x = Vector3.Cross(y, pole);
        if (x.LengthSquared() < 1e-6f) x = Vector3.Cross(y, Vector3.UnitZ);
        if (x.LengthSquared() < 1e-6f) x = Vector3.UnitX;
        x = Vector3.Normalize(x);
        var z = Vector3.Cross(x, y);
        var o = at ?? from;
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, o.X, o.Y, o.Z, 1);
    }

    /// <returns>Where the muzzle is, in the world.</returns>
    public Vector3 Draw(UnitKind kind, in Matrix4x4 world, in Pose p, Vector4 tint, Vector4 tone)
    {
        var kit = _kits[(int)kind] ?? throw new ArgumentException($"{kind} is a vehicle", nameof(kind));
        var body = world;
        var crouch = p.Crouch;
        if (p.Fall > 0)
        {
            // The knees give, then over they go.
            crouch = Math.Max(crouch, 0.7f * Smooth(p.Fall * 2.5f) * (1 - Smooth((p.Fall - 0.6f) * 2.5f)));
            var tip = Smooth((p.Fall - 0.2f) / 0.8f);
            tip *= tip;
            body = Matrix4x4.CreateRotationX((p.Forward ? 1 : -1) * MathF.PI / 2 * tip) * Matrix4x4.CreateTranslation(0, 0.13f * tip, 0) * world;
        }
        var walk = p.Stride * (1 - crouch);
        var bob = walk * (0.018f + 0.035f * p.Run) * MathF.Abs(MathF.Cos(p.Phase)) - walk * 0.01f;
        var hip = float.Lerp(StandHip, KneelHip, crouch) - bob + MathF.Sin(p.Breath * 1.7f) * 0.004f * (1 - walk);
        var lean = 0.07f * walk + 0.22f * p.Run * walk + 0.16f * crouch - 0.04f * p.Kick + 0.012f * MathF.Sin(p.Breath * 0.9f);
        var aim = p.Aim * (1 - p.Low) * (1 - p.Fall);
        var twist = 0.38f * aim + 0.08f * walk * MathF.Sin(p.Phase);
        var torso = Matrix4x4.CreateRotationY(twist) * Matrix4x4.CreateRotationX(lean) * Matrix4x4.CreateTranslation(0, hip, 0);
        var torsoWorld = torso * body;

        // Legs: each foot goes where the step puts it, or where kneeling does.
        for (var side = -1; side <= 1; side += 2)
        {
            var swing = p.Phase + (side < 0 ? 0 : MathF.PI);
            var reach = walk * (0.24f + 0.18f * p.Run);
            var lift = MathF.Max(0, MathF.Cos(swing)) * walk * (0.09f + 0.1f * p.Run);
            var stepping = new Vector3(side * 0.11f, Ankle + lift, MathF.Sin(swing) * reach);
            var kneeling = side < 0 ? new Vector3(-0.13f, Ankle, 0.30f) : new Vector3(0.13f, 0.11f, -0.40f);
            var foot = Vector3.Lerp(stepping, kneeling, crouch);
            var root = new Vector3(side * 0.10f, hip, 0);
            var pole = side > 0 ? Vector3.Normalize(new Vector3(0, -0.4f * crouch, 1)) : Vector3.UnitZ;
            var (knee, ankle) = Reach(root, foot, Thigh, Shin, pole);
            _meshes.Draw(_thigh, Bone(root, knee, Vector3.UnitX) * body, kit.Trousers);
            _meshes.Draw(_shin, Bone(knee, ankle, Vector3.UnitX) * body, kit.Trousers);
            var toes = side > 0 ? -1.0f * crouch : 0;
            _meshes.Draw(_boot, Matrix4x4.CreateRotationX(toes - lift * 1.6f) * Matrix4x4.CreateTranslation(ankle) * body);
        }

        _meshes.Draw(kit.Jacket, torsoWorld, tint);
        _meshes.Draw(kit.Gear, torsoWorld);
        _meshes.Draw(_head, torsoWorld, tone);

        // The rifle, in the frame of the chest: across it, low, or at the shoulder and pointing straight ahead.
        var carry = Quaternion.CreateFromYawPitchRoll(-0.75f + 0.06f * walk * MathF.Sin(p.Phase), -0.9f, 0.25f);
        var low = Quaternion.CreateFromYawPitchRoll(-0.3f, 0.5f, 0);
        var level = Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateRotationX(-lean) * Matrix4x4.CreateRotationY(-twist));
        var q = Quaternion.Slerp(Quaternion.Slerp(carry, low, p.Low), level, aim);
        var at = Vector3.Lerp(Vector3.Lerp(new Vector3(0.12f, 0.29f, 0.17f), new Vector3(0.13f, 0.20f, 0.2f), p.Low), new Vector3(0.11f, 0.47f, 0.05f), aim);
        var rifle = Matrix4x4.CreateRotationX(-0.12f * p.Kick) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(at - Vector3.Transform(new Vector3(0, 0, 0.05f * p.Kick), q));
        _meshes.Draw(kit.Rifle, rifle * torsoWorld);

        // Arms reach for the grip and the fore-end.
        var grips = new[] { Vector3.Transform(new Vector3(0, -0.07f, 0.24f), rifle), Vector3.Transform(new Vector3(0, -0.035f, 0.45f + (kit.Length - 0.45f) * 0.25f), rifle) };
        for (var i = 0; i < 2; i++)
        {
            var right = i == 0;
            var shoulder = right ? ShoulderR : ShoulderL;
            var (elbow, hand) = Reach(shoulder, grips[i], Upper, Fore, new Vector3(right ? 0.7f : -0.6f, -1, right ? -0.4f : -0.2f));
            var upper = Bone(shoulder, elbow, Vector3.UnitZ);
            var fore = Bone(elbow, hand, Vector3.UnitZ);
            _meshes.Draw(_upper, upper * torsoWorld, tint);
            _meshes.Draw(_fore, fore * torsoWorld, tint * new Vector4(0.92f, 0.92f, 0.92f, 1));
            _meshes.Draw(_hand, Bone(elbow, hand, Vector3.UnitZ, hand) * torsoWorld, tone);
            if (!right && kit.Arm is { } band) _meshes.Draw(band, upper * torsoWorld);
            if (!right && kit.Shield is { } shield) _meshes.Draw(shield, Matrix4x4.CreateTranslation(hand) * torsoWorld);
        }
        return Vector3.Transform(new Vector3(0, 0.01f, kit.Length), rifle * torsoWorld);
    }
}
