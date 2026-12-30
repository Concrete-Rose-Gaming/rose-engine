// Writes who has how many coins. Its object has no Online: every player has a screen of their own.
public partial class ScoreBoard : Behaviour
{
    public override void Update(float seconds) => Object.Get<ScreenText>()!.Text = string.Join("\n", Scene.Players
        .Select(p => (Name: p.IsMe ? "You" : p.Name, Coins: p.Object?.Get<Collector>()?.Coins ?? 0))
        .OrderByDescending(p => p.Coins).Select(p => $"{p.Name}: {p.Coins}"));
}
