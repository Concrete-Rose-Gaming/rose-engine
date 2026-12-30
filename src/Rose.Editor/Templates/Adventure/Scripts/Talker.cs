// One thing a person can say, and when.
[DataStruct]
public partial struct Saying
{
    [DataTip("It is said only if this holds: something the player has, such as \"Mill key\", \"!Mill key\" for not having it, or \"3 embers\". Empty: always.")]
    public string When;
    [DataLines] [DataTip("What is said. An empty line begins the next page.")]
    public string Text;
    [DataTip("What the player has afterwards, such as \"lantern\". Empty: nothing new.")]
    public string Gives;
}

// Somebody to talk to, or a sign to read.
public partial class Talker : Near
{
    [DataTip("The name over what is said.")]
    public string Speaker = "";
    [DataTip("The first in the list that fits is said.")]
    public List<Saying> Says = [];
    [DataTip("A menu that opens afterwards, such as a shop.")]
    public string OpensMenu = "";

    public override void Use(Hero hero)
    {
        foreach (var s in Says)
        {
            if (!Story.Holds(Scene, s.When)) continue;
            // People look at who they talk to. Signs don't.
            if (Object.Get<Model3D>() is not null)
            {
                var way = hero.Object.WorldPosition - Object.WorldPosition;
                Object.Rotation.Y = MathF.Atan2(way.X, way.Z) * 180 / MathF.PI;
            }
            SpeechBox.Say(Scene, Speaker, s.Text, s.Gives, OpensMenu);
            return;
        }
    }
}
