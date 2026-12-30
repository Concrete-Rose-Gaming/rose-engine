// What a player has collected. It is on the Player prefab, so everybody has one of their own.
public partial class Collector : Behaviour
{
    // Shared: the server changes it, and all players get to know.
    [Shared] public int Coins;

    // This runs on the server. The colour is a field of the engine's own Model 3D, and those are shared as well.
    public override void Start()
    {
        Vector4[] colors = [new(1, 1, 1, 1), new(1, 0.72f, 0.5f, 1), new(0.6f, 0.85f, 1, 1), new(1, 0.65f, 0.85f, 1)];
        if (Player is { } player) Object.Get<Model3D>()!.Color = colors[(player.Number - 1) % colors.Length];
    }
}
