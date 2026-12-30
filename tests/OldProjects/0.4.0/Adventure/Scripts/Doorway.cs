// The way to another scene. Who comes back from there stands in front of it.
public partial class Doorway : Near
{
    [DataTip("The name of the scene.")]
    public string LeadsTo = "";
    [DataTip("It opens only if this holds, such as \"Mill key\". Empty: always.")]
    public string Needs = "";
    [DataLines] [DataTip("What is said when it stays shut.")]
    public string Shut = "It is locked.";
    [DataTip("Heard when it opens.")]
    public AssetId Sound;

    // Doors look the way that people come out.
    public Vector3 InFront => Object.WorldPosition + Vector3.Transform(Vector3.UnitZ, Object.WorldOrientation) * 1.3f;

    public override void Use(Hero hero)
    {
        if (!Story.Holds(Scene, Needs))
        {
            SpeechBox.Say(Scene, "", Shut);
            return;
        }
        Audio.Play(Sound);
        Scene.Progress.Set("came from", Scene.Name);
        Curtain.GoTo(Scene, LeadsTo);
    }
}
