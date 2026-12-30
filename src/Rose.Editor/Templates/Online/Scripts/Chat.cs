// What players say to each other. It is on the Text Box that they type in; the text that hangs on it has what was said.
public partial class Chat : Behaviour
{
    [DataTip("How many lines stay.")]
    public int Lines = 6;

    private readonly List<string> _said = new();

    // Each player's own screen: the server types nothing.
    public override RunsOn RunsOn => RunsOn.Players;

    public override void Update(float seconds)
    {
        if (Input.Button("Chat").TakePress()) Object.Get<TextBox>()!.StartTyping();
    }

    // With the player who pressed Enter. What they typed goes to the server.
    public override void OnEnter(string text)
    {
        Object.Get<TextBox>()!.Text = "";
        if (text.Trim().Length > 0) TellServer(text.Trim());
    }

    // On the server. It shares the text with all players. Somebody may send more than the box lets them type, so it cuts that off.
    public override void OnAsked(Player player, string message)
    {
        _said.Add($"{player.Name}: {(message.Length > 100 ? message[..100] : message)}");
        if (_said.Count > Lines) _said.RemoveAt(0);
        Object.Children.First().Get<ScreenText>()!.Text = string.Join("\n", _said);
    }
}
