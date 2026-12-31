namespace Rose.Scenes;

/// <summary>What the actions of a <see cref="Button"/> need and do. A new one is a line here, and nothing else has to know of it.</summary>
internal static class ButtonActions
{
    /// <param name="Run">Does it.</param>
    /// <param name="Usable">Whether it can be done now. Null: always.</param>
    private sealed record Doing(Action<Button, Scene> Run, Func<Button, Scene, bool>? Usable = null);

    private static readonly Dictionary<ButtonAction, Doing> All = new()
    {
        [ButtonAction.OpenMenu] = new((b, s) => s.Menus.Show(b.Aim)),
        [ButtonAction.CloseMenu] = new((_, s) => s.Menus.Close()),
        [ButtonAction.GoToScene] = new((b, s) => s.Load(b.Aim)),
        [ButtonAction.RestartScene] = new((_, s) => s.Load(s.Name)),
        [ButtonAction.Quit] = new((_, s) => s.Quit()),
        [ButtonAction.SaveGame] = new((b, s) => b.Save(s)),
        [ButtonAction.LoadGame] = new((b, s) => s.LoadGame(b.Game), (b, s) => s.Role == SceneRole.Alone && s.HasGame(b.Game)),
        [ButtonAction.ChangeKey] = new((b, s) => s.Menus.WaitForKey(b)),
        [ButtonAction.GoOnline] = new((b, s) => { b.Connects(s); s.GoOnline(In(s, TextBoxUse.PlayerName), In(s, TextBoxUse.Password)); }, IsOffline),
        [ButtonAction.MakeRoom] = new((b, s) => { b.Connects(s); s.MakeRoom(In(s, TextBoxUse.PlayerName), In(s, TextBoxUse.Password)); }, IsOffline),
        [ButtonAction.JoinRoom] = new((b, s) => { b.Connects(s); s.JoinRoom(In(s, TextBoxUse.RoomCode), In(s, TextBoxUse.PlayerName), In(s, TextBoxUse.Password)); }, IsOffline),
        [ButtonAction.GoOffline] = new((b, s) =>
        {
            if (s.Connection != ConnectionState.Offline) s.GoOffline();
            else if (b.Aim.Length > 0) s.Load(b.Aim);
        }),
        [ButtonAction.ResetKeys] = new((_, s) => s.Host.Controls.Reset()),
        [ButtonAction.NewGame] = new((b, s) => { s.Progress.Clear(); s.Load(b.Aim); }),
    };

    internal static bool Knows(ButtonAction action) => All.ContainsKey(action);

    /// <summary>Whether pressing the button would do anything now.</summary>
    public static bool Usable(Button b, Scene scene) => !All.TryGetValue(b.Does, out var doing) || (doing.Usable?.Invoke(b, scene) ?? true);

    /// <param name="scene">Where the button was pressed. A script that heard of it may have taken the button out by now.</param>
    public static void Run(Button b, Scene scene)
    {
        if (All.TryGetValue(b.Does, out var doing)) doing.Run(b, scene);
    }

    private static bool IsOffline(Button b, Scene scene) => scene.Connection == ConnectionState.Offline;
    private static string In(Scene scene, TextBoxUse use) => scene.All<TextBox>().FirstOrDefault(b => b.Holds == use)?.Text?.Trim() ?? "";
}
