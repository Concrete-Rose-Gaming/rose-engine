// The old haint of the bayou: a Haint that gets faster and calls others when the light reaches it, and that held on to an ember.
public partial class OldHaint : Haint
{
    [DataTip("The object it was holding, switched off until it is gone.")]
    public string Holds = "Ember of the old haint";

    public override void Start()
    {
        base.Start();
        if (Story.Has(Scene, Holds)) Object.Destroy();
    }

    protected override void OnStruck()
    {
        Speed += 0.35f;
        // Never more than a few at a time.
        if (Scene.All<Haint>().Count(h => h is not OldHaint && Vector3.Distance(h.Object.Position, Home) < Strays) >= 3) return;
        Scene.Spawn("Haint", Home + new Vector3(Strength % 2 == 0 ? 3 : -3, 0, 2));
    }

    protected override void OnGone()
    {
        if (Scene.FindTemplate(Holds) is not { } ember) return;
        ember.Position = Home;
        ember.Active = true;
        Messages.Show(Scene, "The old haint is at rest.");
    }
}
