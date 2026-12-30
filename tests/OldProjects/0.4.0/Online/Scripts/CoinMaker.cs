// Keeps coins on the island. It runs on the server, and the coins that it makes appear for all players.
public partial class CoinMaker : Behaviour
{
    [DataRange(1, 50)] [DataTip("How many there are at a time.")]
    public int Coins = 5;
    [DataTip("Seconds until there is a new one.")]
    public float Wait = 2;
    [DataTip("Heard by everybody when one is collected.")]
    public AssetId Sound;

    private float _time;

    // Each object that hangs on this one is a place for a coin.
    public override void Start()
    {
        for (var i = 0; i < Coins; i++) Make();
    }

    public override void FixedUpdate(float seconds)
    {
        if (Scene.All<Coin>().Count() >= Coins) return;
        _time += seconds;
        if (_time < Wait) return;
        _time = 0;
        Make();
    }

    private void Make()
    {
        var free = Object.Children.Where(spot => !Scene.All<Coin>().Any(c => Vector3.Distance(c.Object.WorldPosition, spot.WorldPosition) < 0.5f)).ToList();
        if (free.Count > 0) Scene.Spawn("Coin", free[Random.Shared.Next(free.Count)].WorldPosition);
    }

    // A server has no speakers: it tells the players, and what they hear happens in OnTold.
    public void Collected() => TellEveryone("collected");
    public override void OnTold(string message) => Audio.Play(Sound);
}
