# On the screen

## A health bar

On an object with a **Slider** whose **PlayerMovesIt** is off. It uses the `Health` of [Health and fighting](fighting.md).

```csharp
public partial class ShowsHealth : Behaviour
{
    public string Of = "Player";

    public override void Update(float seconds)
    {
        var bar = Object.Get<Slider>()!;
        var wanted = Scene.Find(Of)?.Get<Health>() is { } health ? health.Now / (float)health.Most : 0;
        bar.Value += (wanted - bar.Value) * MathF.Min(1, seconds * 10); // glides there
    }
}
```

## A countdown

On an object with a **Screen Text**.

```csharp
public partial class Countdown : Behaviour
{
    public float Seconds = 60;
    [DataTip("The menu that opens when time is up.")]
    public string Menu = "Time is up";

    public override void Update(float seconds)
    {
        if (Seconds <= 0) return;
        Seconds = MathF.Max(0, Seconds - seconds);
        var left = (int)MathF.Ceiling(Seconds);
        var text = Object.Get<ScreenText>()!;
        text.Text = $"{left / 60}:{left % 60:00}";
        if (left <= 10) text.Color = new Vector4(1, 0.35f, 0.35f, 1);
        if (Seconds <= 0) Scene.OpenMenu(Menu);
    }
}
```

## Letters one by one

For speech. On an object with a **Screen Text**; other scripts call `Say`. `Next` is a control of your own, for going on faster.

```csharp
public partial class Speech : Behaviour
{
    public string First = "Hello there.";
    public float LettersPerSecond = 40;

    private string _all = "";
    private float _shown;

    public bool Done => _shown >= _all.Length;

    public override void Start() => Say(First);

    public void Say(string text) => (_all, _shown) = (text, 0);

    public override void Update(float seconds)
    {
        if (Input.Button("Next").TakePress()) _shown = _all.Length;
        _shown = MathF.Min(_all.Length, _shown + LettersPerSecond * seconds);
        Object.Get<ScreenText>()!.Text = _all[..(int)_shown];
    }
}
```

## Numbers that float up

Make a **Label** with this script into a prefab called `Number`. Then `FloatingNumber.Show(Scene, place, "-3")` in any script lets one rise.

```csharp
public partial class FloatingNumber : Behaviour
{
    public float Life = 0.8f;
    public float Rises = 90;

    private float _age;

    public static void Show(Scene scene, Vector3 at, string text) => scene.Spawn("Number", at).Get<Label>()!.Text = text;

    public override void Update(float seconds)
    {
        _age += seconds;
        Object.Position += new Vector3(0, Rises * seconds, 0);
        Object.Get<Label>()!.Color.W = Math.Clamp(2 - 2 * _age / Life, 0, 1);
        if (_age >= Life) Object.Destroy();
    }
}
```
