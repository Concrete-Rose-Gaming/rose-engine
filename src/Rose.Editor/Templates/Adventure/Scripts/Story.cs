// What the whole game remembers, asked and told in one place, so that no other script has to know the names.
// It is not a component: any script can use it, as in Story.Coins(Scene).
public static class Story
{
    public static readonly string[] EmberNames = ["Ember of the bayou", "Ember of the mill", "Ember of the old haint"];

    public static bool Has(Scene scene, string what) => scene.Progress.Get(what, false);
    public static void Give(Scene scene, string what) => scene.Progress.Set(what, true);

    public static int Coins(Scene scene) => scene.Progress.Get("coins", 0);
    public static void AddCoins(Scene scene, int count) => scene.Progress.Set("coins", Coins(scene) + count);

    public static int Embers(Scene scene) => EmberNames.Count(e => Has(scene, e));

    // A few things are asked for in many places.
    public const string Lantern = "lantern", MillKey = "Mill key", LampIsLit = "the lamp is lit";

    // The line under the hearts, which says what to do next.
    public static string Task(Scene scene) =>
        Has(scene, LampIsLit) ? "The lamp is lit. Enjoy the morning." :
        !Has(scene, Lantern) ? "Talk to Miss Odette, by the big lamp." :
        Embers(scene) == EmberNames.Length ? "Bring the three embers to the big lamp." :
        Has(scene, MillKey) && !Has(scene, EmberNames[1]) ? "The mill key fits the old mill, east of town." :
        "Find the three embers of the lamp.";

    // Whether a condition from the Inspector holds. "Mill key" is that the player has it, "!Mill key" that they do not, "3 embers"
    // that they have as many. Nothing always holds.
    public static bool Holds(Scene scene, string condition)
    {
        if (condition.Length == 0) return true;
        if (condition[0] == '!') return !Holds(scene, condition[1..]);
        if (condition.EndsWith(" embers") && int.TryParse(condition[..^7], out var count)) return Embers(scene) >= count;
        return Has(scene, condition);
    }
}
