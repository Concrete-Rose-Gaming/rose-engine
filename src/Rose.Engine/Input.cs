using System.Numerics;
using SDL3;

namespace Rose;

/// <summary>Physical keys by position (US layout names), so WASD stays WASD on AZERTY.</summary>
public enum Key : ushort
{
    /// <summary>No key.</summary>
    None = 0,
    /// <summary>The key where A is on an American keyboard.</summary>
    A = SDL.Scancode.A,
    /// <summary>The key where B is on an American keyboard.</summary>
    B = SDL.Scancode.B,
    /// <summary>The key where C is on an American keyboard.</summary>
    C = SDL.Scancode.C,
    /// <summary>The key where D is on an American keyboard.</summary>
    D = SDL.Scancode.D,
    /// <summary>The key where E is on an American keyboard.</summary>
    E = SDL.Scancode.E,
    /// <summary>The key where F is on an American keyboard.</summary>
    F = SDL.Scancode.F,
    /// <summary>The key where G is on an American keyboard.</summary>
    G = SDL.Scancode.G,
    /// <summary>The key where H is on an American keyboard.</summary>
    H = SDL.Scancode.H,
    /// <summary>The key where I is on an American keyboard.</summary>
    I = SDL.Scancode.I,
    /// <summary>The key where J is on an American keyboard.</summary>
    J = SDL.Scancode.J,
    /// <summary>The key where K is on an American keyboard.</summary>
    K = SDL.Scancode.K,
    /// <summary>The key where L is on an American keyboard.</summary>
    L = SDL.Scancode.L,
    /// <summary>The key where M is on an American keyboard.</summary>
    M = SDL.Scancode.M,
    /// <summary>The key where N is on an American keyboard.</summary>
    N = SDL.Scancode.N,
    /// <summary>The key where O is on an American keyboard.</summary>
    O = SDL.Scancode.O,
    /// <summary>The key where P is on an American keyboard.</summary>
    P = SDL.Scancode.P,
    /// <summary>The key where Q is on an American keyboard.</summary>
    Q = SDL.Scancode.Q,
    /// <summary>The key where R is on an American keyboard.</summary>
    R = SDL.Scancode.R,
    /// <summary>The key where S is on an American keyboard.</summary>
    S = SDL.Scancode.S,
    /// <summary>The key where T is on an American keyboard.</summary>
    T = SDL.Scancode.T,
    /// <summary>The key where U is on an American keyboard.</summary>
    U = SDL.Scancode.U,
    /// <summary>The key where V is on an American keyboard.</summary>
    V = SDL.Scancode.V,
    /// <summary>The key where W is on an American keyboard.</summary>
    W = SDL.Scancode.W,
    /// <summary>The key where X is on an American keyboard.</summary>
    X = SDL.Scancode.X,
    /// <summary>The key where Y is on an American keyboard.</summary>
    Y = SDL.Scancode.Y,
    /// <summary>The key where Z is on an American keyboard.</summary>
    Z = SDL.Scancode.Z,
    /// <summary>The 1 in the row above the letters.</summary>
    D1 = SDL.Scancode.Alpha1,
    /// <summary>The 2 in the row above the letters.</summary>
    D2 = SDL.Scancode.Alpha2,
    /// <summary>The 3 in the row above the letters.</summary>
    D3 = SDL.Scancode.Alpha3,
    /// <summary>The 4 in the row above the letters.</summary>
    D4 = SDL.Scancode.Alpha4,
    /// <summary>The 5 in the row above the letters.</summary>
    D5 = SDL.Scancode.Alpha5,
    /// <summary>The 6 in the row above the letters.</summary>
    D6 = SDL.Scancode.Alpha6,
    /// <summary>The 7 in the row above the letters.</summary>
    D7 = SDL.Scancode.Alpha7,
    /// <summary>The 8 in the row above the letters.</summary>
    D8 = SDL.Scancode.Alpha8,
    /// <summary>The 9 in the row above the letters.</summary>
    D9 = SDL.Scancode.Alpha9,
    /// <summary>The 0 in the row above the letters.</summary>
    D0 = SDL.Scancode.Alpha0,
    /// <summary>Enter.</summary>
    Enter = SDL.Scancode.Return,
    /// <summary>Escape.</summary>
    Escape = SDL.Scancode.Escape,
    /// <summary>Backspace.</summary>
    Backspace = SDL.Scancode.Backspace,
    /// <summary>Delete.</summary>
    Delete = SDL.Scancode.Delete,
    /// <summary>Home.</summary>
    Home = SDL.Scancode.Home,
    /// <summary>End.</summary>
    End = SDL.Scancode.End,
    /// <summary>Enter on the number pad.</summary>
    KeypadEnter = SDL.Scancode.KpEnter,
    /// <summary>Tab.</summary>
    Tab = SDL.Scancode.Tab,
    /// <summary>The space bar.</summary>
    Space = SDL.Scancode.Space,
    /// <summary>Minus, in the row above the letters.</summary>
    Minus = SDL.Scancode.Minus,
    /// <summary>Equals, which has the plus on it.</summary>
    Equals = SDL.Scancode.Equals,
    /// <summary>Minus on the number pad.</summary>
    KeypadMinus = SDL.Scancode.KpMinus,
    /// <summary>Plus on the number pad.</summary>
    KeypadPlus = SDL.Scancode.KpPlus,
    /// <summary>F1.</summary>
    F1 = SDL.Scancode.F1,
    /// <summary>F2.</summary>
    F2 = SDL.Scancode.F2,
    /// <summary>F3.</summary>
    F3 = SDL.Scancode.F3,
    /// <summary>F4.</summary>
    F4 = SDL.Scancode.F4,
    /// <summary>F5.</summary>
    F5 = SDL.Scancode.F5,
    /// <summary>F6.</summary>
    F6 = SDL.Scancode.F6,
    /// <summary>F7.</summary>
    F7 = SDL.Scancode.F7,
    /// <summary>F8.</summary>
    F8 = SDL.Scancode.F8,
    /// <summary>F9.</summary>
    F9 = SDL.Scancode.F9,
    /// <summary>F10.</summary>
    F10 = SDL.Scancode.F10,
    /// <summary>F11.</summary>
    F11 = SDL.Scancode.F11,
    /// <summary>F12.</summary>
    F12 = SDL.Scancode.F12,
    /// <summary>The arrow right.</summary>
    Right = SDL.Scancode.Right,
    /// <summary>The arrow left.</summary>
    Left = SDL.Scancode.Left,
    /// <summary>The arrow down.</summary>
    Down = SDL.Scancode.Down,
    /// <summary>The arrow up.</summary>
    Up = SDL.Scancode.Up,
    /// <summary>Ctrl on the left.</summary>
    LeftCtrl = SDL.Scancode.LCtrl,
    /// <summary>Shift on the left.</summary>
    LeftShift = SDL.Scancode.LShift,
    /// <summary>Alt on the left.</summary>
    LeftAlt = SDL.Scancode.LAlt,
    /// <summary>Ctrl on the right.</summary>
    RightCtrl = SDL.Scancode.RCtrl,
    /// <summary>Shift on the right.</summary>
    RightShift = SDL.Scancode.RShift,
    /// <summary>Alt on the right.</summary>
    RightAlt = SDL.Scancode.RAlt,
}

/// <summary>A button of the mouse.</summary>
public enum MouseButton : byte
{
    /// <summary>No button.</summary>
    None = 0,
    /// <summary>The left button.</summary>
    Left = 1,
    /// <summary>The middle button, or the wheel pressed.</summary>
    Middle = 2,
    /// <summary>The right button.</summary>
    Right = 3,
    /// <summary>The button at the side that goes back.</summary>
    Back = 4,
    /// <summary>The button at the side that goes forward.</summary>
    Forward = 5,
}

/// <summary>
/// A named button the game reads instead of raw keys. Anything bound to it holds it down: keys, mouse buttons, and what is on
/// a gamepad. A press is latched until a fixed tick consumes it with <see cref="TakePress"/>, so a tap shorter than one
/// 20 Hz tick still counts exactly once.
/// </summary>
public sealed class InputButton
{
    private readonly List<InputBinding> _bindings = new();
    private readonly Input _input;
    private bool _latched, _tapped;

    internal InputButton(string name, Input input)
    {
        Name = name;
        _input = input;
    }

    /// <summary>The name of the action.</summary>
    public string Name { get; }
    /// <summary>What it is bound to. Any of them presses it.</summary>
    public IReadOnlyList<InputBinding> Bindings => _bindings;
    /// <summary>Held right now.</summary>
    public bool IsDown { get; private set; }
    /// <summary>How far it is pressed, from 0 to 1: a stick or a trigger can be part of the way, a key is always all the way.</summary>
    public float Value { get; private set; }
    /// <summary>Where the pointer was when the button last went down: compare with <see cref="Input.Pointer"/> to tell a click from a drag.</summary>
    public Vector2 PressedAt { get; private set; }

    /// <summary>Add mouse buttons that press it.</summary>
    /// <param name="buttons">The buttons to add.</param>
    /// <returns>The action itself, to bind more.</returns>
    public InputButton Bind(params MouseButton[] buttons) => Bind(Array.ConvertAll(buttons, b => (InputBinding)b));
    /// <summary>Add keys that press it.</summary>
    /// <param name="keys">The keys to add.</param>
    /// <returns>The action itself, to bind more.</returns>
    public InputButton Bind(params Key[] keys) => Bind(Array.ConvertAll(keys, k => (InputBinding)k));
    /// <summary>Add gamepad buttons that press it.</summary>
    /// <param name="buttons">The buttons to add.</param>
    /// <returns>The action itself, to bind more.</returns>
    public InputButton Bind(params PadButton[] buttons) => Bind(Array.ConvertAll(buttons, b => (InputBinding)b));

    /// <summary>Add keys and buttons of any kind that press it.</summary>
    /// <param name="bindings">What to add. Those that are there already are not added again.</param>
    /// <returns>The action itself, to bind more.</returns>
    public InputButton Bind(params InputBinding[] bindings)
    {
        foreach (var b in bindings)
            if (!b.IsNone && !_bindings.Contains(b)) _bindings.Add(b);
        Refresh(_input);
        return this;
    }

    /// <summary>Take off everything it is bound to.</summary>
    public void Unbind()
    {
        _bindings.Clear();
        Refresh(_input);
    }

    /// <summary>True once per press: the first call after the button went down.</summary>
    public bool TakePress()
    {
        var pressed = _latched;
        _latched = false;
        return pressed;
    }

    /// <summary>It is down, or was in between since this was last asked.</summary>
    internal bool TakeTap()
    {
        var tapped = _tapped || IsDown;
        _tapped = false;
        return tapped;
    }

    internal void Refresh(Input input)
    {
        var down = false;
        Value = 0;
        foreach (var b in _bindings)
        {
            down |= input.IsDown(b);
            Value = MathF.Max(Value, b.IsPad ? input.Pressed(b.Pad) : input.IsDown(b) ? 1 : 0);
        }
        if (down && !IsDown)
        {
            _latched = _tapped = true;
            PressedAt = input.Pointer;
        }
        IsDown = down;
    }

    internal void Clear()
    {
        (IsDown, Value) = (false, 0);
        _latched = _tapped = false;
    }

    /// <summary>For the controls of a player who is elsewhere: it has no bindings, and is told what they do.</summary>
    internal void Set(bool down, float value)
    {
        if (down && !IsDown) _latched = true;
        (IsDown, Value) = (down, value);
    }
}

/// <summary>
/// A named direction from four sets of keys (left, right, down, up) or a gamepad's stick, for movement. Opposite keys
/// cancel, and diagonals are not faster. +y is up, like the world.
/// </summary>
public sealed class InputAxis2D
{
    private readonly List<(InputBinding Left, InputBinding Right, InputBinding Down, InputBinding Up)> _bindings = new();
    private readonly List<PadStick> _sticks = new();
    private readonly Input _input;

    internal InputAxis2D(string name, Input input)
    {
        Name = name;
        _input = input;
    }

    /// <summary>The name of the direction.</summary>
    public string Name { get; }
    /// <summary>Length 0 to 1. Keys are always all the way; a stick can be part of it.</summary>
    public Vector2 Value { get; private set; }

    /// <summary>Add four keys or buttons that push it, such as A, D, S and W.</summary>
    /// <param name="left">Pushes to -x.</param>
    /// <param name="right">Pushes to +x.</param>
    /// <param name="down">Pushes to -y.</param>
    /// <param name="up">Pushes to +y.</param>
    /// <returns>The direction itself, to bind more.</returns>
    public InputAxis2D Bind(InputBinding left, InputBinding right, InputBinding down, InputBinding up)
    {
        _bindings.Add((left, right, down, up));
        Refresh(_input);
        return this;
    }

    /// <summary>Add a stick of the gamepad.</summary>
    /// <param name="stick">Which stick.</param>
    /// <returns>The direction itself, to bind more.</returns>
    public InputAxis2D Bind(PadStick stick)
    {
        if (!_sticks.Contains(stick)) _sticks.Add(stick);
        Refresh(_input);
        return this;
    }

    /// <summary>Take off everything it is bound to.</summary>
    public void Unbind()
    {
        _bindings.Clear();
        _sticks.Clear();
        Refresh(_input);
    }

    internal void Refresh(Input input)
    {
        var v = Vector2.Zero;
        foreach (var (left, right, down, up) in _bindings)
        {
            if (input.IsDown(left)) v.X -= 1;
            if (input.IsDown(right)) v.X += 1;
            if (input.IsDown(down)) v.Y -= 1;
            if (input.IsDown(up)) v.Y += 1;
        }
        v = Vector2.Clamp(v, -Vector2.One, Vector2.One);
        foreach (var stick in _sticks) v += input.Stick(stick);
        Value = v.LengthSquared() > 1 ? Vector2.Normalize(v) : v;
    }

    internal void Clear() => Value = Vector2.Zero;
}

/// <summary>
/// Typed input actions. A game declares its actions once (<see cref="Button"/>, <see cref="Axis2D"/>),
/// binds keys to them, and reads the actions in <c>FixedUpdate</c>. The engine feeds key events that
/// overlays (the dev tools) did not take, so typing in an ImGui box does not move the player.
/// Keys are released when the window loses focus. All gamepads that are plugged in count as one.
/// </summary>
public sealed partial class Input
{
    private readonly bool[] _down = new bool[(int)SDL.Scancode.Count];
    private readonly bool[] _mouse = new bool[8];
    private float _wheel;
    private readonly Dictionary<string, InputButton> _buttons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, InputAxis2D> _axes = new(StringComparer.Ordinal);

    /// <summary>A named action that is pressed or not, such as Jump. The first time it is made, with nothing bound to it.</summary>
    /// <param name="name">The name of the action.</param>
    public InputButton Button(string name)
    {
        if (!_buttons.TryGetValue(name, out var b)) _buttons[name] = b = new InputButton(name, this);
        return b;
    }

    /// <summary>A named direction, such as Move. The first time it is made, with nothing bound to it.</summary>
    /// <param name="name">The name of the direction.</param>
    public InputAxis2D Axis2D(string name)
    {
        if (!_axes.TryGetValue(name, out var a)) _axes[name] = a = new InputAxis2D(name, this);
        return a;
    }

    /// <summary>Whether a key is held down now.</summary>
    /// <param name="key">Which key.</param>
    public bool IsDown(Key key) => (uint)key < (uint)_down.Length && _down[(int)key];

    /// <summary>Whether what a control is bound to is held down now.</summary>
    /// <param name="binding">A key, a mouse button or something on a gamepad.</param>
    public bool IsDown(InputBinding binding) => IsDown(binding.Key) || IsDown(binding.Mouse) || IsDown(binding.Pad);

    /// <summary>Whether a mouse button is held down now.</summary>
    /// <param name="button">Which button.</param>
    public bool IsDown(MouseButton button) => (uint)button < (uint)_mouse.Length && _mouse[(int)button];

    /// <summary>The mouse in framebuffer pixels, from the top-left of the game's picture, +y down: the space <see cref="Render.Camera"/> picks in.</summary>
    public Vector2 Pointer { get; private set; }
    /// <summary>False until the mouse has been over the window, and after it leaves: nothing should look hovered then.</summary>
    public bool HasPointer { get; private set; }
    /// <summary>
    /// Set it, and the pointer is gone and the mouse stays with the game, to turn a camera with <see cref="MouseMoved"/>. Then
    /// there is no <see cref="Pointer"/>. Clear it for a menu.
    /// </summary>
    public bool HoldsMouse
    {
        get => _holds;
        set
        {
            _holds = value;
            if (value) HasPointer = false;
        }
    }
    private bool _holds;

    /// <summary>How far the mouse has moved since the last frame, in window units, +y down: for <c>Update</c>.</summary>
    public Vector2 MouseMoved { get; private set; }

    /// <summary>Feed a movement of the mouse (the engine does this; tests can too).</summary>
    /// <param name="by">How far, in pixels, +y down.</param>
    public void AddMouseMove(Vector2 by) => MouseMoved += by;
    internal void EndFrame() => MouseMoved = default;

    /// <summary>Framebuffer pixels per window unit, for high-density screens. The engine keeps it current.</summary>
    internal float PixelDensity { get; set; } = 1f;
    /// <summary>Where the game's picture starts in the window, in framebuffer pixels (<see cref="Render.Renderer.View"/>).</summary>
    internal Vector2 Origin { get; set; }

    /// <summary>Wheel steps since the last call; positive is away from you (zoom in).</summary>
    public float TakeWheel()
    {
        var w = _wheel;
        _wheel = 0;
        return w;
    }

    /// <summary>Feed the pointer position in framebuffer pixels (the engine does this; tests can too).</summary>
    /// <param name="position">Where it is, from the top left.</param>
    public void SetPointer(Vector2 position)
    {
        if (HoldsMouse) return;
        Pointer = position;
        HasPointer = true;
    }

    /// <summary>Feed a mouse button (the engine does this; tests can too).</summary>
    /// <param name="button">Which button.</param>
    /// <param name="down">Pressed or let go.</param>
    public void SetMouseButton(MouseButton button, bool down)
    {
        if (button == MouseButton.None || (uint)button >= (uint)_mouse.Length || _mouse[(int)button] == down) return;
        if (down) UsesPad = false;
        if (down && Caught(button)) return;
        _mouse[(int)button] = down;
        Refresh();
    }

    /// <summary>Feed the mouse wheel (the engine does this; tests can too).</summary>
    /// <param name="steps">How far it was turned. Above 0 is away from the player.</param>
    public void AddWheel(float steps) => _wheel += steps;

    /// <summary>Feed a key change (the engine does this; tests can too).</summary>
    /// <param name="key">Which key.</param>
    /// <param name="down">Pressed or let go.</param>
    public void SetKey(Key key, bool down)
    {
        if ((uint)key >= (uint)_down.Length || key == Key.None) return;
        if (down && IsTyping)
        {
            _typed.Enqueue(new Typed("", key));
            return;
        }
        if (_down[(int)key] == down) return;
        if (down) UsesPad = false;
        if (down && Caught(key)) return;
        _down[(int)key] = down;
        Refresh();
    }

    /// <summary>Release everything (focus lost).</summary>
    public void ReleaseAll()
    {
        Array.Clear(_down);
        Array.Clear(_mouse);
        ReleasePads();
        _wheel = 0;
        foreach (var b in _buttons.Values) b.Clear();
        foreach (var a in _axes.Values) a.Clear();
    }

    private void Refresh()
    {
        RefreshPads();
        foreach (var b in _buttons.Values) b.Refresh(this);
        foreach (var a in _axes.Values) a.Refresh(this);
    }

    /// <summary>Feed one SDL event. Presses the overlays took are ignored; releases always count.</summary>
    internal void Handle(in SDL.Event e, bool consumedByOverlay)
    {
        switch ((SDL.EventType)e.Type)
        {
            case SDL.EventType.KeyDown or SDL.EventType.TextInput when IsTyping:
                if (!consumedByOverlay) Typing(e);
                break;
            case SDL.EventType.KeyDown when (!consumedByOverlay || IsCatching) && !e.Key.Repeat:
                SetKey((Key)e.Key.Scancode, true);
                break;
            // Releases always count, or a key pressed before an overlay grabbed focus would stick.
            case SDL.EventType.KeyUp:
                SetKey((Key)e.Key.Scancode, false);
                break;
            case SDL.EventType.MouseMotion:
                AddMouseMove(new Vector2(e.Motion.XRel, e.Motion.YRel));
                SetPointer(new Vector2(e.Motion.X, e.Motion.Y) * PixelDensity - Origin);
                break;
            case SDL.EventType.MouseButtonDown:
                SetPointer(new Vector2(e.Button.X, e.Button.Y) * PixelDensity - Origin);
                if (!consumedByOverlay || IsCatching) SetMouseButton((MouseButton)e.Button.Button, true);
                break;
            case SDL.EventType.MouseButtonUp:
                SetPointer(new Vector2(e.Button.X, e.Button.Y) * PixelDensity - Origin);
                SetMouseButton((MouseButton)e.Button.Button, false);
                break;
            case SDL.EventType.MouseWheel when !consumedByOverlay:
                AddWheel(e.Wheel.Direction == SDL.MouseWheelDirection.Flipped ? -e.Wheel.Y : e.Wheel.Y);
                break;
            case SDL.EventType.GamepadAdded:
                AddPad(e.GDevice.Which);
                break;
            case SDL.EventType.GamepadRemoved:
                RemovePad(e.GDevice.Which);
                break;
            case SDL.EventType.GamepadButtonDown:
            case SDL.EventType.GamepadButtonUp:
                if (e.GButton.Button <= (byte)SDL.GamepadButton.DPadRight) SetPad((PadButton)(e.GButton.Button + 1), e.GButton.Down, e.GButton.Which);
                break;
            case SDL.EventType.GamepadAxisMotion:
                MoveAxis(e.GAxis.Which, (SDL.GamepadAxis)e.GAxis.Axis, e.GAxis.Value);
                break;
            case SDL.EventType.WindowMouseLeave:
                HasPointer = false;
                break;
            case SDL.EventType.WindowFocusLost:
                ReleaseAll();
                break;
        }
    }
}
