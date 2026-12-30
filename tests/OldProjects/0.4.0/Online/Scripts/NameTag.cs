// Shows whose character this is.
public partial class NameTag : Behaviour
{
    // Only to look at, so it runs with every player and not on the server.
    public override RunsOn RunsOn => RunsOn.Players;

    public override void Update(float seconds) => Object.Get<Label>()!.Text = Player is { IsMe: false } player ? player.Name : "";
}
