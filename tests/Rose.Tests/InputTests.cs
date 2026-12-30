using System.Numerics;
using Rose.Data;
using Rose.Scenes;
using SDL3;

namespace Rose.Tests;

public sealed class InputTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-input-").FullName;
    private readonly Input _input = new();
    private readonly SceneHost _host;

    public InputTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), _input);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static void Frame(ScenePlayer play) { play.FixedUpdate(1 / 60f); play.Update(1 / 60f); }

    [Fact]
    public void AGamepadHoldsDownWhatItIsBoundTo()
    {
        var jump = _input.Button("test").Bind(Key.Space, PadButton.South, PadButton.RightTrigger);
        Assert.False(_input.UsesPad);
        _input.SetPad(PadButton.South, true);
        Assert.True(jump.IsDown && jump.TakePress() && _input.UsesPad);
        Assert.False(jump.TakePress());
        _input.SetKey(Key.Space, true);
        _input.SetPad(PadButton.South, false);
        Assert.True(jump.IsDown && !_input.UsesPad);
        _input.SetKey(Key.Space, false);
        Assert.False(jump.IsDown || jump.TakePress());

        // From half way, and it does not flutter there.
        _input.SetTrigger(PadButton.RightTrigger, 0.4f);
        Assert.False(jump.IsDown);
        Assert.InRange(jump.Value, 0.3f, 0.4f);
        _input.SetTrigger(PadButton.RightTrigger, 0.6f);
        _input.SetTrigger(PadButton.RightTrigger, 0.5f);
        Assert.True(jump.IsDown);
        _input.SetTrigger(PadButton.RightTrigger, 0.4f);
        Assert.False(jump.IsDown);
    }

    [Fact]
    public void AStickRestsAtZeroAndReachesOne()
    {
        var axis = _input.Axis2D("test").Bind(Key.A, Key.D, Key.S, Key.W).Bind(PadStick.Left);
        _input.SetStick(PadStick.Left, new(0.15f, -0.1f));
        Assert.Equal(Vector2.Zero, axis.Value);
        _input.SetStick(PadStick.Left, new(0, 0.5f));
        Assert.InRange(axis.Value.Y, 0.3f, 0.5f);
        _input.SetStick(PadStick.Left, new(0.7f, 0.7f));
        Assert.Equal(1, axis.Value.Length(), 3);
        Assert.True(_input.IsDown(PadButton.LeftStickUp) && _input.IsDown(PadButton.LeftStickRight));
        // Keys and stick together are not faster.
        _input.SetKey(Key.W, true);
        Assert.Equal(1, axis.Value.Length(), 3);
        _input.ReleaseAll();
        Assert.Equal(Vector2.Zero, axis.Value);
        Assert.False(_input.IsDown(PadButton.LeftStickUp));
    }

    [Fact]
    public void SeveralGamepadsCountAsOne()
    {
        _input.SetPad(PadButton.South, true, 1);
        _input.SetPad(PadButton.South, true, 2);
        _input.SetPad(PadButton.South, false, 1);
        Assert.True(_input.IsDown(PadButton.South));
        _input.SetStick(PadStick.Left, new(1, 0), 1);
        _input.SetStick(PadStick.Left, new(0, 0.1f), 2);
        Assert.Equal(new Vector2(1, 0), _input.Stick(PadStick.Left));
    }

    [Fact] // SDL's own pretend gamepad, so that its events are the real ones
    public void SdlTellsAboutGamepads()
    {
        Assert.True(SDL.InitSubSystem(SDL.InitFlags.Gamepad), SDL.GetError());
        nint stick = 0;
        uint id = 0;
        try
        {
            SDL.InitInterface(ref System.Runtime.CompilerServices.Unsafe.AsRef(in _pretend));
            _pretend.Type = SDL.JoystickType.Gamepad;
            (_pretend.NAxes, _pretend.NButtons) = (6, 15);
            id = SDL.AttachVirtualJoystick(in _pretend);
            Assert.True(id != 0, SDL.GetError());
            stick = SDL.OpenJoystick(id);
            Pump();
            SDL.SetJoystickVirtualButton(stick, (int)SDL.GamepadButton.DPadRight, true);
            SDL.SetJoystickVirtualAxis(stick, (int)SDL.GamepadAxis.LeftY, short.MinValue);
            SDL.SetJoystickVirtualAxis(stick, (int)SDL.GamepadAxis.RightTrigger, short.MaxValue);
            SDL.UpdateJoysticks();
            Pump();
            Assert.True(_input.IsDown(PadButton.Right));
            Assert.False(_input.IsDown(PadButton.Left));
            Assert.Equal(new Vector2(0, 1), _input.Stick(PadStick.Left)); // up is +y, unlike SDL's
            Assert.True(_input.IsDown(PadButton.RightTrigger));
            Assert.NotEmpty(_input.NameOf(PadButton.South));
            // Pulled out while something was held.
            SDL.CloseJoystick(stick);
            stick = 0;
            SDL.DetachVirtualJoystick(id);
            id = 0;
            Pump();
            Assert.False(_input.IsDown(PadButton.Right) || _input.IsDown(PadButton.RightTrigger));
            Assert.Equal(Vector2.Zero, _input.Stick(PadStick.Left));
        }
        finally
        {
            if (stick != 0) SDL.CloseJoystick(stick);
            if (id != 0) SDL.DetachVirtualJoystick(id);
            SDL.QuitSubSystem(SDL.InitFlags.Gamepad);
        }

        void Pump() { while (SDL.PollEvent(out var e)) _input.Handle(e, consumedByOverlay: false); }
    }

    private SDL.VirtualJoystickDesc _pretend;

    [Theory]
    [InlineData("Space")]
    [InlineData("Mouse Left")]
    [InlineData("Pad RightTrigger")]
    public void KeysAreWrittenAndRead(string text)
    {
        Assert.True(InputBinding.TryParse(text, out var binding));
        Assert.Equal(text, binding.ToString());
        Assert.NotEmpty(_input.NameOf(binding));
    }

    [Theory]
    [InlineData("")]
    [InlineData("4")]
    [InlineData("None")]
    [InlineData("Pad")]
    [InlineData("Pad 3")]
    [InlineData("Pad None")]
    [InlineData("space")]
    public void WhatIsNotAKeyIsNotRead(string text) => Assert.False(InputBinding.TryParse(text, out _));

    [Fact]
    public void APlayerWalksAndJumpsWithAGamepadAndHalfAsFastWithHalfAStick()
    {
        float Walked(float push)
        {
            var scene = new Scene(_host) { Name = "test" };
            var me = scene.Add("me");
            me.Add(new PlayerControl { Speed = 100 });
            var play = new ScenePlayer(scene, _ => scene);
            _input.SetStick(PadStick.Left, new(push, 0));
            for (var i = 0; i < 60; i++) Frame(play);
            _input.ReleaseAll();
            return me.Position.X;
        }
        Assert.Equal(100, Walked(1), 1);
        Assert.Equal(-100, Walked(-1), 1);
        Assert.InRange(Walked(0.575f), 49, 51);

        var jumps = new Scene(_host) { Name = "test", Is3D = false };
        var floor = jumps.Add("floor");
        floor.Add(new BoxCollider { Size = new(500, 20, 1) });
        var you = jumps.Add("you");
        you.Position = new(0, 21, 0);
        you.Add(new BoxCollider { Size = new(20, 20, 1) });
        you.Add(new PlayerControl { Style = ControlStyle.Platformer });
        var game = new ScenePlayer(jumps, _ => jumps);
        for (var i = 0; i < 10; i++) Frame(game);
        _input.SetPad(PadButton.South, true);
        for (var i = 0; i < 10; i++) Frame(game);
        Assert.True(you.Position.Y > 50);
    }

    [Fact]
    public void ANewKeyTakesTheFirstPlaceAndSwapsWithWhoHadIt()
    {
        var c = _host.Controls;
        c.Change("Jump", Key.J);
        Assert.Equal([Key.J, PadButton.South], _input.Button("Jump").Bindings);
        c.Change("Jump", Key.D); // was Right
        Assert.Equal([Key.D, PadButton.South], _input.Button("Jump").Bindings);
        Assert.Equal([Key.J, Key.Right, PadButton.LeftStickRight, PadButton.Right], _input.Button("Right").Bindings);
        c.Change("Left", Key.Left); // its own second one
        Assert.Equal([Key.Left, Key.A, PadButton.LeftStickLeft, PadButton.Left], _input.Button("Left").Bindings);
        c.Change("Jump", PadButton.LeftShoulder); // the key stays
        Assert.Equal([Key.D, PadButton.LeftShoulder], _input.Button("Jump").Bindings);
        Assert.Equal(["Left", "Right", "Jump"], c.Chosen.Select(x => x.Name));
        _input.SetKey(Key.D, true);
        Assert.True(_input.Button("Jump").IsDown && !_input.Button("Right").IsDown);
        c.Reset();
        Assert.Empty(c.Chosen);
        Assert.True(_input.Button("Right").IsDown);
    }

    [Fact]
    public void TextsNameTheKeysThePlayerUses()
    {
        var c = _host.Controls;
        Assert.Equal("Walk with WASD, jump with Space.", c.Fill("Walk with {Up,Left,Down,Right}, jump with {Jump}."));
        Assert.Equal("A and D", c.Fill("{Left, Right}"));
        Assert.Equal("{Score} { {} } A {", c.Fill("{Score} { {} } {Left} {"));
        _input.SetPad(PadButton.East, true);
        Assert.Equal("Walk with Left stick, jump with A.", c.Fill("Walk with {Up,Left,Down,Right}, jump with {Jump}."));
        _input.SetKey(Key.F, true);
        c.Change("Up", Key.Up);
        Assert.Equal("Up arrow, A, S and D", c.Fill("{Up,Left,Down,Right}"));
        c.Define([.. Control.BuiltIn, new("Shoot", [])]);
        Assert.Equal("-", c.Fill("{Shoot}"));
    }

    [Fact]
    public void AMenuWorksWithAGamepadAndAsksForAKey()
    {
        var scene = new Scene(_host) { Name = "test" };
        void Put(string name, Behaviour b, float y, string? on)
        {
            var o = scene.Add(name);
            if (on is not null) o.SetParent(scene.Find(on), stay: false);
            o.Position = new(0, y, 0);
            o.Add(b);
        }
        Put("pause", new Menu { Escape = true }, 0, null);
        Put("resume", new Button { Spot = ScreenSpot.Middle, Does = ButtonAction.CloseMenu }, 100, "pause");
        Put("jump", new Button { Spot = ScreenSpot.Middle, Does = ButtonAction.ChangeKey, Target = "Jump" }, 0, "pause");
        Put("reset", new Button { Spot = ScreenSpot.Middle, Does = ButtonAction.ResetKeys }, -100, "pause");
        var play = new ScenePlayer(scene, _ => scene);
        Frame(play);
        void Tap(InputBinding b)
        {
            Set(b, true); Frame(play); Set(b, false); Frame(play);
            void Set(InputBinding x, bool down) { if (x.IsPad) _input.SetPad(x.Pad, down); else _input.SetKey(x.Key, down); }
        }

        Tap(PadButton.East); // goes back, but never opens
        Assert.Null(scene.OpenedMenu);
        Tap(PadButton.Start);
        Assert.Equal("pause", scene.OpenedMenu);
        _input.SetStick(PadStick.Left, new(0, -1));
        Frame(play);
        _input.SetStick(PadStick.Left, default);
        Tap(PadButton.South);
        Assert.Equal(scene.Find("jump"), scene.Menus.Waiting?.Object);

        // Whatever is pressed now is the answer, also what the menu itself listens to.
        Tap(Key.Down);
        Assert.Null(scene.Menus.Waiting);
        Assert.Equal(Key.Down, _input.Button("Jump").Bindings[0]);
        Assert.True(scene.Menus.IsLit(scene.Find("jump")!.Get<Button>()!));

        Tap(PadButton.South);
        Tap(Key.Escape); // leaves it, and the menu stays open
        Assert.Null(scene.Menus.Waiting);
        Assert.Equal("pause", scene.OpenedMenu);
        Assert.Equal(Key.Down, _input.Button("Jump").Bindings[0]);

        Tap(PadButton.South);
        _input.SetStick(PadStick.Right, new(0, 1));
        Frame(play);
        _input.SetStick(PadStick.Right, new(0.1f, 0.98f)); // still held: it does nothing else
        Frame(play);
        Assert.Equal(PadButton.RightStickUp, _input.Button("Jump").Bindings[1]);
        Assert.False(_input.Button("Jump").IsDown);
        _input.SetStick(PadStick.Right, default);
        _input.SetStick(PadStick.Right, new(0, 1));
        Assert.True(_input.Button("Jump").IsDown);

        Tap(Key.S);
        Tap(Key.Enter);
        Assert.Empty(_host.Controls.Chosen);
        Tap(PadButton.East);
        Assert.Null(scene.OpenedMenu);
        // What the player chose while trying the game in the editor does not stay.
        _host.Controls.Change("Jump", Key.K);
        play.Stop();
        Assert.Empty(_host.Controls.Chosen);
    }

    [Fact]
    public void ProjectsAndPlayersKeepTheirKeys()
    {
        var path = Path.Combine(_folder, "project.rose");
        var project = new GameProject();
        project.Save(path);
        Assert.DoesNotContain("controls", File.ReadAllText(path)); // as every game has it
        project.Controls[4] = new("Jump", [Key.J]);
        project.Controls.Add(new("Shoot", [MouseButton.Left, PadButton.RightTrigger]));
        project.Save(path);
        project = GameProject.Load(path);
        Assert.Equal(["Left", "Right", "Up", "Down", "Jump", "Run", "Shoot"], project.Controls.Select(c => c.Name));
        Assert.Equal([Key.J], project.Controls[4].Keys);
        Assert.Equal([MouseButton.Left, PadButton.RightTrigger], project.Controls[6].Keys);

        var file = Path.Combine(_folder, "own", "settings.json");
        SceneHost Start()
        {
            var host = new SceneHost(new DataStore(_folder), new Input(), Audio.Nothing());
            host.Controls.Define(project.Controls);
            return host;
        }
        var first = Start();
        var settings = new PlayerSettings(file, first);
        settings.Flush();
        Assert.False(File.Exists(file)); // nothing was changed
        first.Controls.Change("Shoot", Key.F);
        var scene = new Scene(first) { Name = "test" };
        var slider = new Slider { Controls = SliderUse.MusicVolume, Value = 0.25f };
        scene.Add("slider").Add(slider);
        slider.Apply();
        settings.Update();
        Assert.False(File.Exists(file)); // not at every step of a slider
        settings.Flush();

        project.Controls[4] = new("Jump", [Key.U]); // the game changed since; what the player did not touch follows
        var second = Start();
        _ = new PlayerSettings(file, second);
        Assert.Equal([Key.F, PadButton.RightTrigger], second.Input.Button("Shoot").Bindings);
        Assert.Equal([Key.U], second.Input.Button("Jump").Bindings);
        Assert.Equal(0.25f, second.Audio.GetVolume(SoundBus.Music));

        File.WriteAllText(file, "{ broken");
        var third = Start();
        _ = new PlayerSettings(file, third);
        Assert.Equal([MouseButton.Left, PadButton.RightTrigger], third.Input.Button("Shoot").Bindings);
    }
}
