// The player who falls in comes out again where they last stood, with one heart less. Crates that fall in come back too.
public partial class Water : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        other.Get<Hero>()?.FallIn();
        other.Get<ComesBack>()?.GoBack();
    }
}
