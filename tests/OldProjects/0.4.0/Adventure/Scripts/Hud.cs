// Hearts, coins, embers, what to do next, and what can be used here. It is on the object that these hang on, in the prefab Screen.
public partial class Hud : Behaviour
{
    public override void Update(float seconds)
    {
        if (Scene.All<Hero>().FirstOrDefault() is not { } hero) return;
        var i = 0;
        foreach (var heart in Object.Children.Where(c => c.Name == "Heart"))
        {
            heart.Get<Panel>()!.Color = i < hero.Health ? new(1, 1, 1, 1) : i < hero.MostHealth ? new(0.1f, 0.1f, 0.16f, 0.6f) : default;
            i++;
        }
        Write("Coins", $"{Story.Coins(Scene)}");
        Write("Embers", $"{Story.Embers(Scene)} / {Story.EmberNames.Length}");
        Write("Task", Story.Task(Scene));
        Write("Hint", Scene.OpenedMenu is null ? hero.Nearest?.Hint ?? "" : "");
    }

    private void Write(string name, string text) => Object.Children.First(c => c.Name == name).Get<ScreenText>()!.Text = text;
}
