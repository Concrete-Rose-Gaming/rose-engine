// Something there is only one of: an ember, a key. The player has it from then on, under the name of its object, and conditions such as
// what a door Needs can ask for it.
public partial class Keepsake : Behaviour
{
    [DataTip("Shown when it is picked up.")]
    public string Message = "You found it.";
    public AssetId Sound;

    public override void Start()
    {
        if (Story.Has(Scene, Object.Name)) Object.Destroy();
    }

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<Hero>() is null || Object.Destroyed) return;
        Story.Give(Scene, Object.Name);
        Messages.Show(Scene, $"{Object.Name}. {Message}");
        Audio.Play(Sound);
        Scene.Spawn("Puff", Object.WorldPosition);
        Object.Destroy();
    }
}
