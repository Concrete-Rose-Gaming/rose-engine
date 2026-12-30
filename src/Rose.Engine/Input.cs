using System.Numerics;
using SDL3;

namespace Rose;

/// <summary>Physical keys by position (US layout names), so WASD stays WASD on AZERTY.</summary>
public enum Key : ushort
{
    None = 0,
    A = SDL.Scancode.A, B = SDL.Scancode.B, C = SDL.Scancode.C, D = SDL.Scancode.D, E = SDL.Scancode.E,
    F = SDL.Scancode.F, G = SDL.Scancode.G, H = SDL.Scancode.H, I = SDL.Scancode.I, J = SDL.Scancode.J,
    K = SDL.Scancode.K, L = SDL.Scancode.L, M = SDL.Scancode.M, N = SDL.Scancode.N, O = SDL.Scancode.O,
    P = SDL.Scancode.P, Q = SDL.Scancode.Q, R = SDL.Scancode.R, S = SDL.Scancode.S, T = SDL.Scancode.T,
    U = SDL.Scancode.U, V = SDL.Scancode.V, W = SDL.Scancode.W, X = SDL.Scancode.X, Y = SDL.Scancode.Y,
    Z = SDL.Scancode.Z,
    D1 = SDL.Scancode.Alpha1, D2 = SDL.Scancode.Alpha2, D3 = SDL.Scancode.Alpha3, D4 = SDL.Scancode.Alpha4, D5 = SDL.Scancode.Alpha5,
    D6 = SDL.Scancode.Alpha6, D7 = SDL.Scancode.Alpha7, D8 = SDL.Scancode.Alpha8, D9 = SDL.Scancode.Alpha9, D0 = SDL.Scancode.Alpha0,
    Enter = SDL.Scancode.Return, Escape = SDL.Scancode.Escape, Backspace = SDL.Scancode.Backspace, Delete = SDL.Scancode.Delete, Home = SDL.Scancode.Home, End = SDL.Scancode.End, KeypadEnter = SDL.Scancode.KpEnter, Tab = SDL.Scancode.Tab,
    Space = SDL.Scancode.Space, Minus = SDL.Scancode.Minus, Equals = SDL.Scancode.Equals, KeypadMinus = SDL.Scancode.KpMinus, KeypadPlus = SDL.Scancode.KpPlus,
    F1 = SDL.Scancode.F1, F2 = SDL.Scancode.F2, F3 = SDL.Scancode.F3, F4 = SDL.Scancode.F4, F5 = SDL.Scancode.F5, F6 = SDL.Scancode.F6,
    F7 = SDL.Scancode.F7, F8 = SDL.Scancode.F8, F9 = SDL.Scancode.F9, F10 = SDL.Scancode.F10, F11 = SDL.Scancode.F11, F12 = SDL.Scancode.F12,
    Right = SDL.Scancode.Right, Left = SDL.Scancode.Left, Down = SDL.Scancode.Down, Up = SDL.Scancode.Up,
    LeftCtrl = SDL.Scancode.LCtrl, LeftShift = SDL.Scancode.LShift, LeftAlt = SDL.Scancode.LAlt,
    RightCtrl = SDL.Scancode.RCtrl, RightShift = SDL.Scancode.RShift, RightAlt = SDL.Scancode.RAlt,
}

public enum MouseButton : byte { None = 0, Left = 1, Middle = 2, Right = 3, Back = 4, Forward = 5 }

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

    public string Name { get; }
    public IReadOnlyList<InputBinding> Bindings => _bindings;
    /// <summary>Held right now.</summary>
    public bool IsDown { get; private set; }
    /// <summary>How far it is pressed, from 0 to 1: a stick or a trigger can be part of the way, a key is always all the way.</summary>
    public float Value { get; private set; }
    /// <summary>Where the pointer was when the button last went down: compare with <see cref="Input.Pointer"/> to tell a click from a drag.</summary>
    public Vector2 PressedAt { get; private set; }

    public InputButton Bind(params MouseButton[] buttons) => Bind(Array.ConvertAll(buttons, b => (InputBinding)b));
    public InputButton Bind(params Key[] keys) => Bind(Array.ConvertAll(keys, k => (InputBinding)k));
    public InputButton Bind(params PadButton[] buttons) => Bind(Array.ConvertAll(buttons, b => (InputBinding)b));

    public InputButton Bind(params InputBinding[] bindings)
    {
        foreach (var b in bindings)
            if (!b.IsNone && !_bindings.Contains(b)) _bindings.Add(b);
        Refresh(_input);
        return this;
    }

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

    public string Name { get; }
    /// <summary>Length 0 to 1. Keys are always all the way; a stick can be part of it.</summary>
    public Vector2 Value { get; private set; }

    public InputAxis2D Bind(InputBinding left, InputBinding right, InputBinding down, InputBinding up)
    {
        _bindings.Add((left, right, down, up));
        Refresh(_input);
        return this;
    }

    public InputAxis2D Bind(PadStick stick)
    {
        if (!_sticks.Contains(stick)) _sticks.Add(stick);
        Refresh(_input);
        return this;
    }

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

    public InputButton Button(string name)
    {
        if (!_buttons.TryGetValue(name, out var b)) _buttons[name] = b = new InputButton(name, this);
        return b;
    }

    public InputAxis2D Axis2D(string name)
    {
        if (!_axes.TryGetValue(name, out var a)) _axes[name] = a = new InputAxis2D(name, this);
        return a;
    }

    public bool IsDown(Key key) => (uint)key < (uint)_down.Length && _down[(int)key];

    public bool IsDown(InputBinding binding) => IsDown(binding.Key) || IsDown(binding.Mouse) || IsDown(binding.Pad);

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
    public void SetPointer(Vector2 position)
    {
        if (HoldsMouse) return;
        Pointer = position;
        HasPointer = true;
    }

    public void SetMouseButton(MouseButton button, bool down)
    {
        if (button == MouseButton.None || (uint)button >= (uint)_mouse.Length || _mouse[(int)button] == down) return;
        if (down) UsesPad = false;
        if (down && Caught(button)) return;
        _mouse[(int)button] = down;
        Refresh();
    }

    public void AddWheel(float steps) => _wheel += steps;

    /// <summary>Feed a key change (the engine does this; tests can too).</summary>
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
