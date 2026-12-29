// Writes how many coins are collected into the Screen Text on the same object.
public partial class CoinCounter : Behaviour
{
    private int _all;

    public override void Start() => _all = Scene.All<Coin>().Count();

    public override void Update(float seconds)
    {
        var left = Scene.All<Coin>().Count();
        Object.Get<ScreenText>()!.Text = left == 0 ? "Go to the end!" : $"Coins {_all - left} / {_all}";
    }
}
