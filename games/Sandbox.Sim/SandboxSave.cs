using System.Numerics;
using Rose.Data;

namespace Sandbox.Sim;

/// <summary>What the Sandbox's server keeps of a player between visits.</summary>
[DataAsset]
public sealed partial class SandboxSave : DataAsset
{
    public int Visits;
    public Vector2 Position;
    public int Floor;
}
