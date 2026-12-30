// A restless spirit. It drifts around its place, comes after a player it sees, and cannot stand the light of the lantern or haint blue.
public partial class Haint : Behaviour
{
    [DataTip("Units per second when it comes after the player.")]
    public float Speed = 2.4f;
    [DataTip("How far it sees.")]
    public float Sees = 6;
    [DataTip("How far it goes from its place.")]
    public float Strays = 8;
    [DataTip("How often the lantern has to reach it.")]
    public int Strength = 1;
    [DataTip("How far from its middle it touches somebody.")]
    public float Width = 0.6f;
    [DataTip("Coins it leaves.")]
    public int Leaves = 1;
    public AssetId GoneSound;

    protected Vector3 Home { get; private set; }
    private Vector3 _pushed;
    private float _time;

    public override void Start()
    {
        Home = Object.Position;
        _time = Object.Id * 1.7f; // so that they don't all sway together
    }

    public override void FixedUpdate(float seconds)
    {
        _time += seconds;
        if (Scene.All<Hero>().FirstOrDefault() is not { } hero) return;
        var me = Object.Position;
        var way = (hero.Object.WorldPosition - me) with { Y = 0 };
        var comes = !hero.OnSafeGround && way.Length() < Sees && Vector3.Distance(hero.Object.WorldPosition, Home) < Strays;
        var wanted = comes ? hero.Object.WorldPosition : Home + new Vector3(MathF.Sin(_time * 0.5f), 0, MathF.Cos(_time * 0.37f)) * 1.5f;
        var step = (wanted - me) with { Y = 0 };
        var speed = comes ? Speed : Speed * 0.4f;
        if (step.Length() > 0.05f)
        {
            me += Vector3.Normalize(step) * MathF.Min(step.Length(), speed * seconds);
            Object.Rotation.Y = MathF.Atan2(step.X, step.Z) * 180 / MathF.PI;
        }
        // Thrown back by the light, for a moment.
        me += _pushed * seconds;
        _pushed *= MathF.Exp(-4 * seconds);
        me.Y = Home.Y + MathF.Sin(_time * 2) * 0.12f;
        Object.Position = me;
        if (comes && way.Length() < Width && MathF.Abs(hero.Object.WorldPosition.Y - me.Y) < 1.6f)
        {
            hero.Hurt();
            Push(hero.Object.WorldPosition, 6);
        }
    }

    public void Strike(Vector3 from)
    {
        Push(from, 9);
        if (--Strength > 0) { OnStruck(); return; }
        Audio.PlayAt(GoneSound, Object.WorldPosition, reach: 15);
        Story.AddCoins(Scene, Leaves);
        Scene.Spawn("Puff", Object.WorldPosition + new Vector3(0, 0.5f, 0));
        OnGone();
        Object.Destroy();
    }

    // For spirits that do more, such as the old one.
    protected virtual void OnStruck() { }
    protected virtual void OnGone() { }

    private void Push(Vector3 from, float speed)
    {
        var away = (Object.Position - from) with { Y = 0 };
        _pushed = (away.Length() > 0.01f ? Vector3.Normalize(away) : Vector3.UnitX) * speed;
    }
}
