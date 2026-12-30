using System.Numerics;

namespace Rose.Scenes;

/// <summary>What is open on a scene's screen, and which button the player is on.</summary>
internal sealed class Menus(Scene scene)
{
    /// <summary>Over what is on the screen all the time, and under everything in a menu.</summary>
    public const int ShadeLayer = 1500;

    private readonly List<Menu> _open = new();
    private bool _started;
    private ScreenItem? _lit, _held;
    private Vector2? _pointer;
    private int _drawn;

    /// <summary>The editor shows this menu's things while something in it is selected.</summary>
    public Menu? Preview { get; set; }
    /// <summary>The editor can leave out all that is on the screen, to see the world behind it.</summary>
    public bool Hidden { get; set; }

    /// <summary>The menu the player sees. Those it was opened from wait under it.</summary>
    public Menu? Open => Preview ?? (_open.Count > 0 ? _open[^1] : null);

    public bool Pausing => _open.Any(m => m.Pauses);
    /// <summary>Escape does something here, so it must not end the game.</summary>
    public bool TakesEscape => Waiting is not null || Typing is not null || _open.Count > 1 || (Open?.Escape ?? scene.All<Menu>().Any(m => m.Escape));

    public bool Shows(ScreenItem item) => !Hidden && (item.Menu is not { } menu || menu == Open);
    /// <summary>The button that asked the player for a new key.</summary>
    public Button? Waiting { get; private set; }

    /// <summary>What the player types in.</summary>
    public TextBox? Typing { get; private set; }

    public void Type(TextBox box)
    {
        box.Begin();
        (Typing, _lit) = (box, box);
        scene.Host.Input.StartTyping();
    }

    private void StopTyping()
    {
        Typing = null;
        if (Open is null) _lit = null;
        scene.Host.Input.StopTyping();
    }

    public bool IsLit(ScreenItem item) => _lit == item;
    public const int LowestLayer = -400;
    public int DrawLayer(ScreenItem item) => Math.Clamp(item.FullLayer, LowestLayer, 400) + (item.Menu is null ? 0 : ShadeLayer + 500);

    /// <summary>Things are drawn back to front: each is a little nearer than the one before.</summary>
    public float NextDepth() => 999 - MathF.Min(_drawn++ * 0.01f, 1998);
    public void BeginDraw() => _drawn = 0;

    /// <summary>A saved game goes on without a menu open, not even its title screen.</summary>
    public void SkipStart() => _started = true;

    /// <summary>Once, when the scene starts playing.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        foreach (var menu in scene.All<Menu>())
            if (menu.OpenAtStart) Show(menu);
    }

    public void Show(string name)
    {
        if (scene.All<Menu>().FirstOrDefault(m => m.Object.Name == name) is { } menu) Show(menu);
        else Log.Warn($"There is no menu called '{name}': no object with that name is switched on and has a Menu component");
    }

    private void Show(Menu menu)
    {
        if (scene.Role == SceneRole.Server) return; // it has no screen, and must not stand still for one
        // One that is open further down is gone back to.
        var at = _open.IndexOf(menu);
        if (at >= 0) _open.RemoveRange(at + 1, _open.Count - at - 1);
        else _open.Add(menu);
        Changed();
    }

    public void Close()
    {
        if (_open.Count == 0) return;
        _open.RemoveAt(_open.Count - 1);
        Changed();
    }

    private void Changed() => (_lit, _held) = (_open.Count > 0 ? First() : null, null);

    private IEnumerable<ScreenItem> Usable()
    {
        // While a menu is open, what is on the screen under it cannot be pressed.
        var open = Open;
        return scene.All<ScreenItem>().Where(i => i.Usable && !i.Faulted && i.Menu == open);
    }

    private ScreenItem? First() => Usable().OrderByDescending(i => i.Place().Middle.Y).ThenBy(i => i.Place().Middle.X).FirstOrDefault();

    /// <summary>The mouse is on something that can be pressed.</summary>
    public bool PointerTaken => _held is not null || (scene.Host.Input.HasPointer && At(scene.Host.Input.Pointer) is not null);

    private ScreenItem? At(Vector2 pointer)
    {
        // The one drawn last is on top.
        ScreenItem? best = null;
        foreach (var item in Usable())
            if (item.Contains(pointer) && (best is null || item.FullLayer >= best.FullLayer)) best = item;
        return best;
    }

    /// <summary>Take the player's input for this frame.</summary>
    /// <param name="tell">Runs a script's reaction, so that one that fails does not stop the rest.</param>
    public void Update(Action<Behaviour, Action<Behaviour>> tell)
    {
        // A menu whose object went away takes its place in the pile with it.
        if (_open.RemoveAll(m => m.Object is not { Destroyed: false, ActiveInScene: true }) > 0) Changed();
        if (_lit is not null && !Usable().Contains(_lit)) _lit = null;

        // Named buttons remember a tap that began and ended between two frames. They are emptied every frame, so one
        // from before a menu opened does not press something in it.
        var input = scene.Host.Input;
        var click = Named("mouse", input);
        bool escape = Taken("escape", Key.Escape, PadButton.Start), press = Taken("press", Key.Enter, Key.Space, PadButton.South), back = Taken("back", PadButton.East),
            up = Taken("up", Key.Up, Key.W, PadButton.Up, PadButton.LeftStickUp), down = Taken("down", Key.Down, Key.S, PadButton.Down, PadButton.LeftStickDown),
            left = Taken("left", Key.Left, Key.A, PadButton.Left, PadButton.LeftStickLeft), right = Taken("right", Key.Right, Key.D, PadButton.Right, PadButton.LeftStickRight);
        var clicked = click.TakePress();

        if (Waiting is { } waiting)
        {
            if (input.TakeCaught() is { } key)
            {
                // Escape only leaves it as it was: without the keys of the menu itself there would be no way back.
                if (key != Key.Escape && key != PadButton.Start && key != PadButton.Guide) scene.Host.Controls.Change(waiting.Target, key);
            }
            else if (input.IsCatching && Usable().Contains(waiting)) return;
            input.StopCatching();
            Waiting = null;
            return;
        }
        if (Typing is { } box)
        {
            // A menu came, or it went away.
            if (!Usable().Contains(box) || escape || back || (clicked && !box.Contains(click.PressedAt))) StopTyping();
            while (Typing is not null && input.TakeTyped(out var typed))
            {
                if (typed.Key is Key.Escape or Key.Tab) StopTyping();
                else if (typed.Key is Key.Enter or Key.KeypadEnter)
                {
                    StopTyping();
                    var text = box.Text;
                    Tell(box.Object, b => b.OnEnter(text), tell);
                }
                else box.Edit(typed);
            }
            if (!clicked) return;
        }
        else input.StopTyping(); // the scene that it was for is gone

        // On a gamepad one button goes back, but unlike Escape it does not open anything.
        escape |= back && (_open.Count > 1 || Open is { Escape: true });

        if (escape)
        {
            if (_open.Count > 1 || Open is { Escape: true }) Close();
            else if (Open is null && scene.All<Menu>().FirstOrDefault(m => m.Escape) is { } menu) Show(menu);
            else return;
            // Keys held while a menu comes or goes start fresh on the other side of it.
            input.ReleaseAll();
            return;
        }

        if (clicked && At(click.PressedAt) is { } hit) (_held, _lit) = (hit, hit);
        if (_held is { } held)
        {
            var on = held.Contains(input.Pointer);
            if (held is Slider slider)
            {
                var (middle, size, _) = slider.Place();
                var pointer = click.IsDown ? input.Pointer : clicked ? click.PressedAt : input.Pointer;
                Slide(slider, (pointer.X - middle.X) / size.X + 0.5f, tell);
            }
            if (click.IsDown) return;
            _held = null;
            if (on && held is Button button) Press(button, tell);
            else if (on && held is TextBox line && Typing != line) Type(line);
            return;
        }

        // The mouse chooses only when it moves: a still one does not fight the keyboard.
        if (!input.HasPointer) _pointer = null;
        else if (_pointer != input.Pointer)
        {
            _pointer = input.Pointer;
            var under = At(input.Pointer);
            if (under is not null || Open is null) _lit = under;
        }
        if (Open is null) return; // the keys are the game's
        if (up) Go(new Vector2(0, 1));
        if (down) Go(new Vector2(0, -1));
        if (_lit is Slider bar)
        {
            if (left != right) Slide(bar, bar.Value + (left ? -0.1f : 0.1f), tell);
        }
        else
        {
            if (left) Go(new Vector2(-1, 0));
            if (right) Go(new Vector2(1, 0));
        }
        if (press && _lit is TextBox empty)
        {
            Type(empty);
        }
        else if (press && _lit is Button chosen)
        {
            input.ReleaseAll(); // Space in a menu is not also a jump
            Press(chosen, tell);
        }

        bool Taken(string name, params InputBinding[] keys)
        {
            var b = input.Button("Rose menu " + name);
            if (b.Bindings.Count == 0) b.Bind(keys);
            return b.TakePress();
        }

        static InputButton Named(string name, Input input) => input.Button("Rose menu " + name).Bind(MouseButton.Left);
    }

    /// <summary>To the nearest thing that way; straight ahead counts as nearer than off to the side.</summary>
    private void Go(Vector2 way)
    {
        if (_lit is null) { _lit = First(); return; }
        var from = _lit.Place().Middle;
        ScreenItem? best = null;
        var bestScore = float.PositiveInfinity;
        foreach (var item in Usable())
        {
            var to = item.Place().Middle - from;
            var ahead = Vector2.Dot(to, way);
            if (item == _lit || ahead < 1) continue;
            var score = ahead + 2 * MathF.Abs(to.X * way.Y - to.Y * way.X);
            if (score < bestScore) (best, bestScore) = (item, score);
        }
        _lit = best ?? _lit;
    }

    private void Press(Button button, Action<Behaviour, Action<Behaviour>> tell)
    {
        scene.Host.Audio.Play(button.Sound, SoundBus.Interface);
        Tell(button.Object, b => b.OnPress(), tell);
        switch (button.Does)
        {
            case ButtonAction.OpenMenu: Show(button.Target); break;
            case ButtonAction.CloseMenu: Close(); break;
            case ButtonAction.GoToScene: scene.Load(button.Target); break;
            case ButtonAction.RestartScene: scene.Load(scene.Name); break;
            case ButtonAction.Quit: scene.Quit(); break;
            case ButtonAction.SaveGame: button.Save(); break;
            case ButtonAction.LoadGame: scene.LoadGame(button.Game); break;
            case ButtonAction.ChangeKey:
                if (!scene.Host.Controls.Has(button.Target)) Log.Warn($"There is no control called '{button.Target}'. Project > Settings has the list");
                else
                {
                    Waiting = button;
                    scene.Host.Input.Catch();
                }
                break;
            case ButtonAction.GoOnline: button.Connects(); scene.GoOnline(In(TextBoxUse.PlayerName), In(TextBoxUse.Password)); break;
            case ButtonAction.MakeRoom: button.Connects(); scene.MakeRoom(In(TextBoxUse.PlayerName), In(TextBoxUse.Password)); break;
            case ButtonAction.JoinRoom: button.Connects(); scene.JoinRoom(In(TextBoxUse.RoomCode), In(TextBoxUse.PlayerName), In(TextBoxUse.Password)); break;
            case ButtonAction.GoOffline when scene.Connection != ConnectionState.Offline: scene.GoOffline(); break;
            case ButtonAction.GoOffline: if (button.Target.Length > 0) scene.Load(button.Target); break;
            case ButtonAction.ResetKeys: scene.Host.Controls.Reset(); break;
            case ButtonAction.NewGame: scene.Progress.Clear(); scene.Load(button.Target); break;
        }

        string In(TextBoxUse use) => scene.All<TextBox>().FirstOrDefault(b => b.Holds == use)?.Text.Trim() ?? "";
    }

    private static void Slide(Slider slider, float value, Action<Behaviour, Action<Behaviour>> tell)
    {
        value = Math.Clamp(value, 0, 1);
        if (value == slider.Value || !float.IsFinite(value)) return;
        slider.Value = value;
        slider.Apply();
        Tell(slider.Object, b => b.OnSlide(value), tell);
    }

    private static void Tell(SceneObject o, Action<Behaviour> action, Action<Behaviour, Action<Behaviour>> tell)
    {
        foreach (var b in o.Behaviours.ToArray())
            // What a player presses is heard where the player is, also by scripts that otherwise run on the server: they can tell it.
            if (!o.Destroyed && (b.Started || !b.Scene.Runs(b)) && !b.Faulted) tell(b, action);
    }
}
