using System.Numerics;
using System.Runtime.CompilerServices;
using CaravanWars.Sim;
using Rose;
using Rose.Animation;
using Rose.Assets;
using Rose.Formats;
using Rose.Render;

namespace CaravanWars;

/// <summary>
/// Vehicles and aircraft built in Blender (tools/soldiers/vehicles.py). Each vehicle has its own pose, so its turret
/// can follow its target and its rotor turn; there are few enough of them for that.
/// </summary>
internal sealed class VehicleModels
{
    private sealed record Kind(Handle<Model> Handle, ModelFile File, int Turret, int Rotor, int TailRotor, int Prop, int Muzzle);
    private readonly Kind?[] _kinds = new Kind?[Enum.GetValues<UnitKind>().Length];
    private readonly ModelBatch _models;
    private readonly ConditionalWeakTable<Soldier, ModelPose> _poses = new();

    public bool Ready { get; }

    public VehicleModels(AssetStore assets, ModelBatch models)
    {
        _models = models;
        var names = new Dictionary<UnitKind, string>
        {
            [UnitKind.Tanks] = "tank", [UnitKind.Trucks] = "technical", [UnitKind.ArmoredCars] = "armored_car",
            [UnitKind.Gunships] = "gunship", [UnitKind.Choppers] = "chopper", [UnitKind.CropDusters] = "crop_duster",
        };
        foreach (var (kind, name) in names)
        {
            var entry = assets.Manifest.Entries.FirstOrDefault(e => e.Name == $"Game/Models/Vehicles/vehicle_{name}");
            if (entry is null) continue;
            var handle = models.Load(assets, entry.Id);
            var file = models.Get(handle).File;
            _kinds[(int)kind] = new Kind(handle, file, file.FindNode("turret"), file.FindNode("rotor"), file.FindNode("tail_rotor"), file.FindNode("prop"), file.FindNode("muzzle"));
        }
        Ready = _kinds.Any(k => k is not null);
    }

    public bool Has(UnitKind kind) => _kinds[(int)kind] is not null;

    /// <summary>
    /// Draw one vehicle. <paramref name="aim"/> is a point in the world its turret turns to (null: straight ahead);
    /// <paramref name="spin"/> turns rotors and propellers (seconds; 0 when standing). Returns the muzzle.
    /// </summary>
    public Vector3 Draw(Soldier m, UnitKind kind, in Matrix4x4 world, Vector4 paint, Vector3? aim, float spin, Vector4? tint = null, int lod = 0)
    {
        var k = _kinds[(int)kind]!;
        var pose = _poses.GetValue(m, _ => new ModelPose(k.File));
        pose.Reset();
        if (k.Turret >= 0 && aim is { } target && Matrix4x4.Invert(world, out var inverse))
        {
            // The target in the vehicle's own space, then the turn about the turret's own up.
            var local = Vector3.Transform(target, inverse) - pose.NodeMatrix(k.Turret).Translation;
            if (local.X * local.X + local.Z * local.Z > 1e-4f)
            {
                var yaw = MathF.Atan2(local.X, local.Z);
                pose.SetRotation(k.Turret, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) * k.File.Nodes[k.Turret].Rotation);
            }
        }
        if (k.Rotor >= 0) pose.SetRotation(k.Rotor, Quaternion.CreateFromAxisAngle(Vector3.UnitY, spin * 31f) * k.File.Nodes[k.Rotor].Rotation);
        if (k.TailRotor >= 0) pose.SetRotation(k.TailRotor, Quaternion.CreateFromAxisAngle(Vector3.UnitX, spin * 47f) * k.File.Nodes[k.TailRotor].Rotation);
        if (k.Prop >= 0) pose.SetRotation(k.Prop, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, spin * 53f) * k.File.Nodes[k.Prop].Rotation);
        _models.Draw(k.Handle, world, pose, tint, paint: paint, lod: lod);
        return k.Muzzle >= 0 ? Vector3.Transform(pose.NodeMatrix(k.Muzzle).Translation, world) : world.Translation;
    }
}
