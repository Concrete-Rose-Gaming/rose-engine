using System.Numerics;
using Rose.Assets;
using Rose.Data;
using Rose.Formats;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>The part of the screen something keeps to, whatever the shape of the window.</summary>
public enum ScreenSpot
{
    /// <summary>The top left corner.</summary>
    TopLeft,
    /// <summary>The middle of the top edge.</summary>
    Top,
    /// <summary>The top right corner.</summary>
    TopRight,
    /// <summary>The middle of the left edge.</summary>
    Left,
    /// <summary>The middle of the screen.</summary>
    Middle,
    /// <summary>The middle of the right edge.</summary>
    Right,
    /// <summary>The bottom left corner.</summary>
    BottomLeft,
    /// <summary>The middle of the bottom edge.</summary>
    Bottom,
    /// <summary>The bottom right corner.</summary>
    BottomRight,
}

/// <summary>
/// Something on the screen instead of in the world: a score, a health bar, a button. The object's position says how far
/// from its <see cref="Spot"/> it is, right and up, on a screen that counts as 720 high: it grows with the window. The
/// object's scale makes it bigger; its rotation is not used. What hangs on another thing of the screen keeps to a spot of
/// that instead, and what hangs on an object with a <see cref="Menu"/> shows only while that menu is open.
/// </summary>
public abstract partial class ScreenItem : Behaviour
{
    /// <summary>The part of the screen it keeps to, or of what it hangs on if that is on the screen too. The object's position moves it from there, right and up; the screen counts as 720 high.</summary>
    [DataTip("The part of the screen it keeps to, or of what it hangs on if that is on the screen too. The object's position moves it from there, right and up; the screen counts as 720 high.")]
    public ScreenSpot Spot;
    /// <summary>Higher layers are drawn over lower ones. Within a layer, things further down the object list are on top. What it hangs on counts with it.</summary>
    [DataTip("Higher layers are drawn over lower ones. Within a layer, things further down the object list are on top. What it hangs on counts with it.")]
    public int Layer;

    /// <summary>Width and height, before the object's scale. 0 is all there is that way: of the screen, or of what it hangs on.</summary>
    internal abstract Vector2 Area { get; }
    internal abstract void DrawAt(in ScreenPainter painter);

    /// <summary>The player can point at it and use it now.</summary>
    internal virtual bool Usable => false;

    /// <summary>The menu it is part of, or null: the nearest one among its object and what that hangs on.</summary>
    public Menu? Menu
    {
        get
        {
            for (var o = Object; o is not null; o = o.Parent)
                if (o.Get<Menu>() is { } menu) return menu;
            return null;
        }
    }

    /// <summary>The nearest thing of the screen that it hangs on.</summary>
    private ScreenItem? Above
    {
        get
        {
            for (var o = Object.Parent; o is not null; o = o.Parent)
                if (o.Get<ScreenItem>() is { } item) return item;
            return null;
        }
    }

    /// <summary>Its own layer and that of what it hangs on.</summary>
    internal int FullLayer => Layer + (Above?.FullLayer ?? 0);

    /// <summary>It is on the screen now: its menu is open, or it needs none.</summary>
    public bool Shown => Scene.Menus.Shows(this);

    /// <summary>Where it is on the screen: its middle and size in pixels, from the bottom-left corner, and how many pixels its own units are.</summary>
    internal (Vector2 Middle, Vector2 Size, Vector2 Unit) Place()
    {
        var (middle, room, unit) = Room();
        var (scale, position) = (Object.Scale * Object.Grown, Object.Position + Object.Moved);
        var own = unit * new Vector2(MathF.Abs(scale.X), MathF.Abs(scale.Y));
        var area = Area;
        var size = new Vector2(area.X > 0 ? area.X * own.X : room.X, area.Y > 0 ? area.Y * own.Y : room.Y);
        return (middle + (Corner(Spot) - new Vector2(0.5f)) * (room - size) + new Vector2(position.X, position.Y) * unit, size, own);
    }

    /// <summary>What it is placed in: the screen, or the thing of the screen that it hangs on.</summary>
    internal (Vector2 Middle, Vector2 Size, Vector2 Unit) Room()
    {
        if (Above is { } above) return above.Place();
        var screen = Scene.Host.ViewSize;
        return (screen * 0.5f, screen, new Vector2(Unit(screen)));
    }

    /// <summary>Pixels in one unit. A window much narrower than most shrinks things, so they do not run into each other.</summary>
    internal static float Unit(Vector2 screen) => MathF.Min(screen.Y / 720, screen.X / 960);

    private static Vector2 Corner(ScreenSpot spot) => new((int)spot % 3 * 0.5f, 1 - (int)spot / 3 * 0.5f);

    /// <param name="pointer">Pixels from the top-left corner, as <see cref="Input.Pointer"/> is.</param>
    internal bool Contains(Vector2 pointer)
    {
        var (middle, size, _) = Place();
        var away = Vector2.Abs(new Vector2(pointer.X, Scene.Host.ViewSize.Y - pointer.Y) - middle);
        return away.X <= size.X * 0.5f && away.Y <= size.Y * 0.5f;
    }

    public override void Draw(Renderer renderer)
    {
        if (!Shown) return;
        var (middle, size, unit) = Place();
        DrawAt(new ScreenPainter(Scene, renderer, middle, size, unit.Y, Scene.Menus.DrawLayer(this), Scene.Menus.IsLit(this)));
    }
}

/// <summary>Draws one <see cref="ScreenItem"/>, each thing over the last.</summary>
internal readonly struct ScreenPainter(Scene scene, Renderer renderer, Vector2 middle, Vector2 size, float scale, int layer, bool lit)
{
    public Vector2 Middle => middle;
    public Vector2 Size => size;
    /// <summary>Pixels in one of the item's own units.</summary>
    public float Scale => scale;
    /// <summary>Pointed at, or chosen with the keyboard.</summary>
    public bool Lit => lit;

    public void Box(Vector2 middle, Vector2 size, Vector4 color, AssetId picture = default)
    {
        var assets = scene.Host.Assets;
        var texture = picture != default && assets.Manifest.Find(picture) is { Kind: AssetKind.Texture } ? assets.LoadTexture(picture) : assets.White;
        renderer.Ui.Draw(texture, new Vector3(middle, scene.Menus.NextDepth()), size, null, new Vector4(new Vector3(color.X, color.Y, color.Z) * color.W, color.W), 0, null, layer);
    }

    public void Text(string text, Vector2 at, Vector2 anchor, in TextStyle style) =>
        renderer.Text.Draw(renderer.Ui, text, new Vector3(at, scene.Menus.NextDepth()), style with { Size = style.Size * scale, Wrap = style.Wrap * scale }, anchor, layer);
}

/// <summary>Text on the screen: a score, a title, a hint. In a script, <c>Object.Get&lt;ScreenText&gt;()!.Text = "Coins: 3"</c>.</summary>
public sealed partial class ScreenText : ScreenItem
{
    /// <summary>{Jump} in it shows the key for that control.</summary>
    [DataTip("{Jump} in it shows the key for that control.")]
    [DataLines] public string Text = "Text";
    /// <summary>A .ttf or .otf file in Content. Leave empty for the engine's own font.</summary>
    [DataTip("A .ttf or .otf file in Content. Leave empty for the engine's own font.")]
    [DataKind(AssetKind.Font)] public AssetId Font;
    /// <summary>How high a line of letters is, on a screen that counts as 720 high.</summary>
    [DataTip("How high a line of letters is, on a screen that counts as 720 high.")]
    public float Size = 32;
    /// <summary>Its colour. The last number is how solid it is.</summary>
    public Vector4 Color = Vector4.One;
    /// <summary>How the lines of longer text line up with each other.</summary>
    [DataTip("How the lines of longer text line up with each other.")]
    public TextAlign Align;
    /// <summary>Where a line goes on in the next. 0 never breaks a line by itself.</summary>
    [DataTip("Where a line goes on in the next. 0 never breaks a line by itself.")]
    public float Wrap;

    private TextStyle Style => new(Size) { Font = Font, Color = Color, Align = Align, Wrap = Wrap };
    private string Filled => Scene.Fill(Text);

    // Never quite 0, which would mean the whole screen.
    internal override Vector2 Area => Vector2.Max(Scene.Host.HasScreen ? Scene.Host.Renderer.Text.Measure(Filled, Style) : default, new Vector2(0.01f));
    internal override void DrawAt(in ScreenPainter p) => p.Text(Filled, p.Middle, new Vector2(0.5f), Style);
}

/// <summary>A coloured box or a picture on the screen: behind text, or as a background.</summary>
public sealed partial class Panel : ScreenItem
{
    /// <summary>Width and height on a screen that counts as 720 high. 0 fills the screen that way, or what it hangs on.</summary>
    [DataTip("Width and height on a screen that counts as 720 high. 0 fills the screen that way, or what it hangs on.")]
    public Vector2 Size = new(400, 300);
    /// <summary>The last number is how solid it is. A picture's colours are multiplied by it.</summary>
    [DataTip("The last number is how solid it is. A picture's colours are multiplied by it.")]
    public Vector4 Color = new(0.10f, 0.09f, 0.14f, 0.85f);
    /// <summary>A PNG file in Content, stretched to the size. Leave empty for a plain box.</summary>
    [DataTip("A PNG file in Content, stretched to the size. Leave empty for a plain box.")]
    [DataKind(AssetKind.Sprite)] public AssetId Picture;

    internal override Vector2 Area => Vector2.Max(Size, default);
    internal override void DrawAt(in ScreenPainter p) => p.Box(p.Middle, p.Size, Color, Picture);
}

/// <summary>What a <see cref="Button"/> does by itself.</summary>
public enum ButtonAction
{
    /// <summary>Nothing: a script on the same object acts in <see cref="Behaviour.OnPress"/>.</summary>
    Nothing,
    /// <summary>Open the menu named by its target.</summary>
    OpenMenu,
    /// <summary>Close the open menu, back to the one before it or to the game.</summary>
    CloseMenu,
    /// <summary>Go to the scene named by its target.</summary>
    GoToScene,
    /// <summary>Start this scene again.</summary>
    RestartScene,
    /// <summary>End the game.</summary>
    Quit,
    /// <summary>Save the game under the name in its target, or "save" when that is empty.</summary>
    SaveGame,
    /// <summary>Load the game saved under the name in its target. It cannot be pressed while there is none.</summary>
    LoadGame,
    /// <summary>Forget the <see cref="Progress"/> made so far, and go to the scene named by its target.</summary>
    NewGame,
    /// <summary>
    /// Ask the player for a new key, or a button of the gamepad, for the control named by its target. A key that did something
    /// else changes places with the old one.
    /// </summary>
    ChangeKey,
    /// <summary>Give every control the keys the game was made with.</summary>
    ResetKeys,
    /// <summary>Go and play on the game's server. While that takes a moment, and when it does not work, the button says so.</summary>
    GoOnline,
    /// <summary>For a game with rooms: the same, into a new room for friends, who need its code.</summary>
    MakeRoom,
    /// <summary>For a game with rooms: the same, into the room whose code is in a <see cref="TextBox"/>.</summary>
    JoinRoom,
    /// <summary>Leave the server, for the scene that the game begins with. A player who is alone goes to the scene named by its target.</summary>
    GoOffline,
}

/// <summary>
/// Something to press on the screen, with the mouse, or with the arrow keys and Enter in a menu. It can open menus and
/// change scenes by itself; scripts on the same object are told in <see cref="Behaviour.OnPress"/>.
/// </summary>
public sealed partial class Button : ScreenItem
{
    /// <summary>{Jump} in it shows the key for that control.</summary>
    [DataTip("{Jump} in it shows the key for that control.")]
    public string Text = "Button";
    /// <summary>What pressing it does.</summary>
    public ButtonAction Does;
    /// <summary>The name of the menu or scene, if what it does needs one. For a saved game it can be empty: only a game with several needs names. To change a key it is the name of the control.</summary>
    [DataTip("The name of the menu or scene, if what it does needs one. For a saved game it can be empty: only a game with several needs names. To change a key it is the name of the control.")]
    public string Target = "";
    /// <summary>Width and height on a screen that counts as 720 high.</summary>
    [DataTip("Width and height on a screen that counts as 720 high.")]
    public Vector2 Size = new(260, 56);
    /// <summary>Its colour. The last number is how solid it is.</summary>
    public Vector4 Color = new(0.29f, 0.25f, 0.40f, 1);
    /// <summary>Its colour while it is pointed at, or chosen with the keyboard.</summary>
    [DataTip("Its colour while it is pointed at, or chosen with the keyboard.")]
    public Vector4 LitColor = new(0.80f, 0.30f, 0.42f, 1);
    /// <summary>A PNG file in Content, stretched to the size. Leave empty for a plain box.</summary>
    [DataTip("A PNG file in Content, stretched to the size. Leave empty for a plain box.")]
    [DataKind(AssetKind.Sprite)] public AssetId Picture;
    /// <summary>The colour of the text on it.</summary>
    public Vector4 TextColor = Vector4.One;
    /// <summary>How high the letters are.</summary>
    public float TextSize = 28;
    /// <summary>A .ttf or .otf file in Content. Leave empty for the engine's own font.</summary>
    [DataTip("A .ttf or .otf file in Content. Leave empty for the engine's own font.")]
    [DataKind(AssetKind.Font)] public AssetId Font;
    /// <summary>Played when it is pressed. Leave empty for none.</summary>
    [DataTip("Played when it is pressed. Leave empty for none.")]
    [DataKind(AssetKind.Sound)] public AssetId Sound;
    /// <summary>What it says for a moment once it has saved the game.</summary>
    [DataTip("What it says for a moment once it has saved the game.")]
    public string SavedText = "Saved";
    /// <summary>What it says while it waits for the player to press a new key.</summary>
    [DataTip("What it says while it waits for the player to press a new key.")]
    public string WaitingText = "Press a key";

    /// <summary>What it says while the game goes online.</summary>
    [DataTip("What it says while the game goes online.")]
    public string ConnectingText = "Connecting...";

    [DataIgnore] private long _saved;
    [DataIgnore] private bool _connects;

    internal override Vector2 Area => Vector2.Max(Size, Vector2.One);
    /// <summary>The target, also when a script set it to nothing.</summary>
    internal string Aim => Target ?? "";
    internal string Game => Aim.Length > 0 ? Aim : Scene.OneGame;
    internal override bool Usable => ButtonActions.Usable(this, Scene);

    /// <summary>It is the one that says how it goes.</summary>
    internal void Connects(Scene scene)
    {
        foreach (var b in scene.All<Button>()) b._connects = b == this;
    }

    private string? Connecting => !_connects ? null : Scene.Connection == ConnectionState.Connecting ? ConnectingText : Scene.ConnectionProblem is { Length: > 0 } problem ? problem : null;

    internal void Save(Scene scene)
    {
        if (scene.SaveGame(Game)) _saved = Environment.TickCount64;
    }

    internal override void DrawAt(in ScreenPainter p)
    {
        var faint = Usable ? Vector4.One : new Vector4(1, 1, 1, 0.35f);
        // The clock on the wall: the game's own stands still while a menu is open.
        var text = _saved != 0 && Environment.TickCount64 - _saved < 1500 ? SavedText : Scene.Menus.Waiting == this ? WaitingText : Connecting is { } says ? says : Scene.Fill(Text);
        var style = new TextStyle(TextSize) { Font = Font, Color = TextColor * faint, Align = TextAlign.Center };
        // Why it could not connect is longer than what the button is made for.
        var wide = text == Connecting ? Scene.Host.Renderer.Text.Measure(text, style with { Size = TextSize * p.Scale }).X + TextSize * p.Scale : 0;
        p.Box(p.Middle, p.Size with { X = Math.Max(p.Size.X, wide) }, (p.Lit ? LitColor : Color) * faint, Picture);
        p.Text(text, p.Middle, new Vector2(0.5f), style);
    }
}

/// <summary>What a <see cref="Slider"/> changes by itself.</summary>
public enum SliderUse
{
    /// <summary>Nothing: scripts read or set its value.</summary>
    Nothing,
    /// <summary>How loud everything is.</summary>
    Volume,
    /// <summary>How loud the music is.</summary>
    MusicVolume,
    /// <summary>How loud the sound effects are.</summary>
    EffectsVolume,
}

/// <summary>
/// A bar that is part full. The player can drag it, or it only shows something, like health. Scripts set and read
/// <see cref="Value"/>, and are told in <see cref="Behaviour.OnSlide"/> when the player moves it.
/// </summary>
public sealed partial class Slider : ScreenItem
{
    /// <summary>Where it is, from 0 to 1.</summary>
    [DataRange(0, 1)] public float Value = 0.5f;
    /// <summary>Turn it off for a bar that only shows something, like health.</summary>
    [DataTip("Turn it off for a bar that only shows something, like health.")]
    public bool PlayerMovesIt = true;
    /// <summary>The loudness it sets by itself.</summary>
    [DataTip("The loudness it sets by itself.")]
    public SliderUse Controls;
    /// <summary>Width and height on a screen that counts as 720 high.</summary>
    [DataTip("Width and height on a screen that counts as 720 high.")]
    public Vector2 Size = new(260, 24);
    /// <summary>The colour of the empty part.</summary>
    public Vector4 Color = new(0.29f, 0.25f, 0.40f, 1);
    /// <summary>The colour of the full part.</summary>
    public Vector4 FullColor = new(0.95f, 0.78f, 0.35f, 1);
    /// <summary>The full part's colour while it is pointed at, or chosen with the keyboard.</summary>
    [DataTip("The full part's colour while it is pointed at, or chosen with the keyboard.")]
    public Vector4 LitColor = new(0.80f, 0.30f, 0.42f, 1);

    internal override Vector2 Area => Vector2.Max(Size, Vector2.One);
    internal override bool Usable => PlayerMovesIt;

    public override void Start()
    {
        // It shows how loud things are, also after another scene's slider changed that.
        Value = Controls switch
        {
            SliderUse.Volume => Audio.MasterVolume,
            SliderUse.MusicVolume => Audio.GetVolume(SoundBus.Music),
            SliderUse.EffectsVolume => Audio.GetVolume(SoundBus.Effects),
            _ => Value,
        };
    }

    // How loud it is belongs to the player, not to a saved game.
    public override void OnLoaded() => Start();

    internal void Apply()
    {
        if (Controls == SliderUse.Volume) Audio.MasterVolume = Value;
        else if (Controls == SliderUse.MusicVolume) Audio.SetVolume(SoundBus.Music, Value);
        else if (Controls == SliderUse.EffectsVolume) Audio.SetVolume(SoundBus.Effects, Value);
        if (Controls != SliderUse.Nothing) Scene.Host.TellVolumeSet();
    }

    internal override void DrawAt(in ScreenPainter p)
    {
        p.Box(p.Middle, p.Size, Color);
        var full = p.Size.X * (float.IsFinite(Value) ? Math.Clamp(Value, 0, 1) : 0);
        if (full > 0) p.Box(p.Middle - new Vector2((p.Size.X - full) * 0.5f, 0), p.Size with { X = full }, p.Lit ? LitColor : FullColor);
    }
}

/// <summary>What a <see cref="TextBox"/> is for by itself.</summary>
public enum TextBoxUse
{
    /// <summary>Nothing: scripts read what is in it.</summary>
    Nothing,
    /// <summary>What the player is called when a button takes them online. The name they had the last time is there already.</summary>
    PlayerName,
    /// <summary>With the name, to come back from another computer. It shows dots.</summary>
    Password,
    /// <summary>The code of a friend's room, for a button that joins it.</summary>
    RoomCode,
}

/// <summary>
/// A line of text that the player can type: a name, a chat. They click it, and are done with Enter, which scripts are told in
/// <see cref="Behaviour.OnEnter"/>, or Escape. Meanwhile the keyboard does nothing else.
/// </summary>
public sealed partial class TextBox : ScreenItem
{
    /// <summary>What is in it. Scripts can read and change it.</summary>
    [DataTip("What is in it. Scripts can read and change it.")]
    public string Text = "";
    /// <summary>Shown faintly while it is empty: what to type here.</summary>
    [DataTip("Shown faintly while it is empty: what to type here.")]
    public string Hint = "Type here";
    /// <summary>The most letters that fit.</summary>
    [DataRange(1, 1000)] [DataTip("The most letters that fit.")]
    public int MaxLength = 100;
    /// <summary>What the buttons that go online take from it, without a script.</summary>
    [DataTip("What the buttons that go online take from it, without a script.")]
    public TextBoxUse Holds;
    /// <summary>Width and height on a screen that counts as 720 high.</summary>
    [DataTip("Width and height on a screen that counts as 720 high.")]
    public Vector2 Size = new(360, 48);
    /// <summary>Its colour. The last number is how solid it is.</summary>
    public Vector4 Color = new(0.16f, 0.14f, 0.22f, 0.95f);
    /// <summary>The colour of its edge while the player types in it, or points at it.</summary>
    [DataTip("The colour of its edge while the player types in it, or points at it.")]
    public Vector4 LitColor = new(0.80f, 0.30f, 0.42f, 1);
    /// <summary>The colour of the text in it.</summary>
    public Vector4 TextColor = Vector4.One;
    /// <summary>How high the letters are.</summary>
    public float TextSize = 26;
    /// <summary>A .ttf or .otf file in Content. Leave empty for the engine's own font.</summary>
    [DataTip("A .ttf or .otf file in Content. Leave empty for the engine's own font.")]
    [DataKind(AssetKind.Font)] public AssetId Font;

    [DataIgnore] private int _caret;

    public override void Start()
    {
        if (Holds == TextBoxUse.PlayerName && string.IsNullOrEmpty(Text)) Text = Scene.LastPlayerName;
    }

    internal override Vector2 Area => Vector2.Max(Size, Vector2.One);
    internal override bool Usable => true;

    /// <summary>The player is typing in it now.</summary>
    public bool IsTyping => Scene.Menus.Typing == this;
    /// <summary>As if the player had clicked it: for a chat that opens with a key.</summary>
    public void StartTyping() => Scene.Menus.Type(this);

    internal void Begin() => _caret = (Text ??= "").Length;

    internal void Edit(Typed typed)
    {
        Text ??= ""; // a script may have set it to nothing
        _caret = Math.Clamp(_caret, 0, Text.Length);
        switch (typed.Key)
        {
            case Key.None:
                var text = string.Concat(typed.Text.Where(c => !char.IsControl(c)));
                var room = Math.Max(0, MaxLength - Text.Length);
                if (text.Length > room) text = text[..(room > 0 && char.IsHighSurrogate(text[room - 1]) ? room - 1 : room)];
                Text = Text.Insert(_caret, text);
                _caret += text.Length;
                break;
            case Key.Backspace: (Text, _caret) = (Text.Remove(Before(_caret), _caret - Before(_caret)), Before(_caret)); break;
            case Key.Delete: Text = Text.Remove(_caret, After(_caret) - _caret); break;
            case Key.Left: _caret = Before(_caret); break;
            case Key.Right: _caret = After(_caret); break;
            case Key.Home: _caret = 0; break;
            case Key.End: _caret = Text.Length; break;
        }
    }

    // Some letters, and every little picture, are two characters to C#.
    private int Before(int at) => at >= 2 && char.IsLowSurrogate(Text[at - 1]) ? at - 2 : Math.Max(0, at - 1);
    private int After(int at) => at + 1 < Text.Length && char.IsHighSurrogate(Text[at]) ? at + 2 : Math.Min(Text.Length, at + 1);

    internal override void DrawAt(in ScreenPainter p)
    {
        var edge = 2 * p.Scale;
        p.Box(p.Middle, p.Size, Color);
        if (IsTyping || p.Lit)
        {
            var (across, up) = (new Vector2((p.Size.X + edge) * 0.5f, 0), new Vector2(0, (p.Size.Y + edge) * 0.5f));
            foreach (var side in (ReadOnlySpan<int>)[-1, 1])
            {
                p.Box(p.Middle + across * side, new Vector2(edge, p.Size.Y + 2 * edge), LitColor);
                p.Box(p.Middle + up * side, new Vector2(p.Size.X, edge), LitColor);
            }
        }
        var style = new TextStyle(TextSize) { Font = Font, Color = TextColor };
        var left = p.Middle - new Vector2(p.Size.X * 0.5f - 10 * p.Scale, 0);
        var width = p.Size.X / p.Scale - 20;
        var written = Text ?? "";
        if (written.Length == 0 && !IsTyping)
        {
            p.Text(Hint, left, new Vector2(0, 0.5f), style with { Color = TextColor with { W = TextColor.W * 0.45f } });
            return;
        }
        var shown = Holds == TextBoxUse.Password ? new string('\u2022', written.Length) : written;
        var caret = Math.Clamp(_caret, 0, shown.Length);
        // What is too long shows the part around where the player types.
        var from = 0;
        while (from < caret && Wide(shown[from..caret]) > width) from += char.IsHighSurrogate(shown[from]) ? 2 : 1;
        var to = shown.Length;
        while (to > caret && Wide(shown[from..to]) > width) to -= char.IsLowSurrogate(shown[to - 1]) ? 2 : 1;
        p.Text(shown[from..to], left, new Vector2(0, 0.5f), style);
        if (IsTyping && Environment.TickCount64 / 500 % 2 == 0)
            p.Box(left + new Vector2(Wide(shown[from..caret]) * p.Scale + edge * 0.5f, 0), new Vector2(edge, TextSize * p.Scale), TextColor);

        float Wide(string text) => text.Length == 0 || !Scene.Host.HasScreen ? 0 : Scene.Host.Renderer.Text.Measure(text, style).X;
    }
}

/// <summary>
/// A menu: the things of the screen that hang on its object show only while it is open. Buttons and
/// <see cref="Scene.OpenMenu"/> open it by the object's name, and Escape can.
/// </summary>
public sealed partial class Menu : Behaviour
{
    /// <summary>Escape opens it, and closes it again: a pause menu.</summary>
    [DataTip("Escape opens it, and closes it again: a pause menu.")]
    public bool Escape;
    /// <summary>It is open when the scene starts: a title screen.</summary>
    [DataTip("It is open when the scene starts: a title screen.")]
    public bool OpenAtStart;
    /// <summary>The game stands still while it is open.</summary>
    [DataTip("The game stands still while it is open.")]
    public bool Pauses = true;
    /// <summary>Drawn over the game, behind the menu. The last number is how solid it is; 0 is none.</summary>
    [DataTip("Drawn over the game, behind the menu. The last number is how solid it is; 0 is none.")]
    public Vector4 Shade = new(0.04f, 0.03f, 0.07f, 0.6f);

    public override void Draw(Renderer renderer)
    {
        if (Shade.W <= 0 || Scene.Menus.Hidden || Scene.Menus.Open != this) return;
        var screen = Scene.Host.ViewSize;
        var color = new Vector4(new Vector3(Shade.X, Shade.Y, Shade.Z) * Shade.W, Shade.W);
        renderer.Ui.Draw(Scene.Host.Assets.White, new Vector3(screen * 0.5f, 0), screen, null, color, 0, null, Menus.ShadeLayer);
    }
}
