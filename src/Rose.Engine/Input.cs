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
    Enter = SDL.Scancode.Return, Escape = SDL.Scancode.Escape, Backspace = SDL.Scancode.Backspace, Tab = SDL.Scancode.Tab,
    Space = SDL.Scancode.Space,
    F1 = SDL.Scancode.F1, F2 = SDL.Scancode.F2, F3 = SDL.Scancode.F3, F4 = SDL.Scancode.F4, F5 = SDL.Scancode.F5, F6 = SDL.Scancode.F6,
    F7 = SDL.Scancode.F7, F8 = SDL.Scancode.F8, F9 = SDL.Scancode.F9, F10 = SDL.Scancode.F10, F11 = SDL.Scancode.F11, F12 = SDL.Scancode.F12,
    Right = SDL.Scancode.Right, Left = SDL.Scancode.Left, Down = SDL.Scancode.Down, Up = SDL.Scancode.Up,
    LeftCtrl = SDL.Scancode.LCtrl, LeftShift = SDL.Scancode.LShift, LeftAlt = SDL.Scancode.LAlt,
    RightCtrl = SDL.Scancode.RCtrl, RightShift = SDL.Scancode.RShift, RightAlt = SDL.Scancode.RAlt,
}

/// <summary>
/// A named button the game reads instead of raw keys. Any bound key holds it down. A press is
/// latched until a fixed tick consumes it with <see cref="TakePress"/>, so a tap shorter than one
/// 20 Hz tick still counts exactly once.
/// </summary>
public sealed class InputButton
{
    private readonly List<Key> _keys = new();
    private readonly Input _input;
    private bool _latched;

    internal InputButton(string name, Input input)
    {
        Name = name;
        _input = input;
    }

    public string Name { get; }
    public IReadOnlyList<Key> Keys => _keys;
    /// <summary>Held right now.</summary>
    public bool IsDown { get; private set; }

    public InputButton Bind(params Key[] keys)
    {
        foreach (var k in keys)
            if (k != Key.None && !_keys.Contains(k)) _keys.Add(k);
        Refresh(_input);
        return this;
    }

    public void Unbind()
    {
        _keys.Clear();
        Refresh(_input);
    }

    /// <summary>True once per press: the first call after the button went down.</summary>
    public bool TakePress()
    {
        var pressed = _latched;
        _latched = false;
        return pressed;
    }

    internal void Refresh(Input input)
    {
        var down = false;
        foreach (var k in _keys) down |= input.IsDown(k);
        if (down && !IsDown) _latched = true;
        IsDown = down;
    }

    internal void Clear()
    {
        IsDown = false;
        _latched = false;
    }
}

/// <summary>
/// A named direction from four sets of keys (left, right, down, up), for movement. Opposite keys
/// cancel, and diagonals are normalized so they are not faster. +y is up, like the world.
/// </summary>
public sealed class InputAxis2D
{
    private readonly List<(Key Left, Key Right, Key Down, Key Up)> _bindings = new();
    private readonly Input _input;

    internal InputAxis2D(string name, Input input)
    {
        Name = name;
        _input = input;
    }

    public string Name { get; }
    /// <summary>Length 0 or 1.</summary>
    public Vector2 Value { get; private set; }

    public InputAxis2D Bind(Key left, Key right, Key down, Key up)
    {
        _bindings.Add((left, right, down, up));
        Refresh(_input);
        return this;
    }

    public void Unbind()
    {
        _bindings.Clear();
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
        Value = v == Vector2.Zero ? v : Vector2.Normalize(v);
    }

    internal void Clear() => Value = Vector2.Zero;
}

/// <summary>
/// Typed input actions. A game declares its actions once (<see cref="Button"/>, <see cref="Axis2D"/>),
/// binds keys to them, and reads the actions in <c>FixedUpdate</c>. The engine feeds key events that
/// overlays (the dev tools) did not take, so typing in an ImGui box does not move the player.
/// Keys are released when the window loses focus. Rebinding and gamepads build on the same actions.
/// </summary>
public sealed class Input
{
    private readonly bool[] _down = new bool[(int)SDL.Scancode.Count];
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

    /// <summary>Feed a key change (the engine does this; tests can too).</summary>
    public void SetKey(Key key, bool down)
    {
        if ((uint)key >= (uint)_down.Length || key == Key.None) return;
        if (_down[(int)key] == down) return;
        _down[(int)key] = down;
        Refresh();
    }

    /// <summary>Release everything (focus lost).</summary>
    public void ReleaseAll()
    {
        Array.Clear(_down);
        foreach (var b in _buttons.Values) b.Clear();
        foreach (var a in _axes.Values) a.Clear();
    }

    private void Refresh()
    {
        foreach (var b in _buttons.Values) b.Refresh(this);
        foreach (var a in _axes.Values) a.Refresh(this);
    }

    /// <summary>Feed one SDL event. Presses the overlays took are ignored; releases always count.</summary>
    internal void Handle(in SDL.Event e, bool consumedByOverlay)
    {
        switch ((SDL.EventType)e.Type)
        {
            case SDL.EventType.KeyDown when !consumedByOverlay && !e.Key.Repeat:
                SetKey((Key)e.Key.Scancode, true);
                break;
            // Releases always count, or a key pressed before an overlay grabbed focus would stick.
            case SDL.EventType.KeyUp:
                SetKey((Key)e.Key.Scancode, false);
                break;
            case SDL.EventType.WindowFocusLost:
                ReleaseAll();
                break;
        }
    }
}
