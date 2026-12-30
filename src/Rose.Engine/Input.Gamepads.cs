using System.Numerics;
using SDL3;

namespace Rose;

public sealed partial class Input
{
    /// <summary>A stick at rest is never quite in the middle, and one pushed to the edge does not always get there.</summary>
    private const float StickRest = 0.2f, StickEdge = 0.95f, TriggerRest = 0.1f;
    /// <summary>A trigger or stick counts as pressed over the first, and until it is under the second: held near the middle it does not flutter.</summary>
    private const float PressedOver = 0.5f, HeldOver = 0.4f;

    private sealed class Pad
    {
        public nint Handle;
        public readonly bool[] Buttons = new bool[(int)PadButton.Right + 1];
        public Vector2 Left, Right;
        public float LeftTrigger, RightTrigger;
    }

    private readonly Dictionary<uint, Pad> _pads = new();
    private readonly bool[] _padDown = new bool[(int)PadButton.RightStickRight + 1];
    private Pad? _lastPad;
    private bool _catching;
    private InputBinding? _caught;
    /// <summary>What was caught goes on being pushed for a while; it does nothing else until it is let go.</summary>
    private PadButton _spent;

    /// <summary>The player last pressed something on a gamepad, not a key: texts can say which button to press accordingly.</summary>
    public bool UsesPad { get; private set; }

    /// <summary>Whether something on a gamepad is held down now. With several gamepads any of them counts.</summary>
    /// <param name="button">The button, trigger or stick direction.</param>
    public bool IsDown(PadButton button) => (uint)button < (uint)_padDown.Length && _padDown[(int)button];

    /// <summary>Where a stick is pushed, at most 1 long, +y up. Exactly zero at rest. With several gamepads, the one pushed furthest.</summary>
    /// <param name="stick">Which stick.</param>
    public Vector2 Stick(PadStick stick)
    {
        var best = Vector2.Zero;
        foreach (var pad in _pads.Values)
        {
            var v = stick == PadStick.Left ? pad.Left : pad.Right;
            if (v.LengthSquared() > best.LengthSquared()) best = v;
        }
        return best;
    }

    /// <summary>How far something on a gamepad is pressed, from 0 to 1. Buttons are always all the way.</summary>
    /// <param name="button">The button, trigger or stick direction.</param>
    public float Pressed(PadButton button)
    {
        if (button == _spent || button == PadButton.None) return 0;
        if (button <= PadButton.Right)
        {
            foreach (var pad in _pads.Values)
                if (pad.Buttons[(int)button]) return 1;
            return 0;
        }
        return HowFar(button);
    }

    private float HowFar(PadButton button)
    {
        if (button is PadButton.LeftTrigger or PadButton.RightTrigger)
        {
            var far = 0f;
            foreach (var pad in _pads.Values) far = MathF.Max(far, button == PadButton.LeftTrigger ? pad.LeftTrigger : pad.RightTrigger);
            return far;
        }
        var stick = Stick(button < PadButton.RightStickUp ? PadStick.Left : PadStick.Right);
        return MathF.Max(0, button switch
        {
            PadButton.LeftStickUp or PadButton.RightStickUp => stick.Y,
            PadButton.LeftStickDown or PadButton.RightStickDown => -stick.Y,
            PadButton.LeftStickLeft or PadButton.RightStickLeft => -stick.X,
            _ => stick.X,
        });
    }

    /// <summary>Feed a gamepad's button (the engine does this; tests can too).</summary>
    /// <param name="button">The button.</param>
    /// <param name="down">Pressed or let go.</param>
    /// <param name="pad">Which gamepad.</param>
    public void SetPad(PadButton button, bool down, uint pad = 0)
    {
        if (button is PadButton.None or > PadButton.Right) return;
        var p = PadOf(pad);
        if (p.Buttons[(int)button] == down) return;
        if (down)
        {
            (_lastPad, UsesPad) = (p, true);
            if (Caught(button)) return;
        }
        p.Buttons[(int)button] = down;
        Refresh();
    }

    /// <summary>Feed where a stick is, from -1 to 1 each way, +y up (the engine does this; tests can too).</summary>
    /// <param name="stick">Which stick.</param>
    /// <param name="raw">Where it is.</param>
    /// <param name="pad">Which gamepad.</param>
    public void SetStick(PadStick stick, Vector2 raw, uint pad = 0)
    {
        var length = raw.Length();
        var v = length <= StickRest ? Vector2.Zero : raw / length * MathF.Min(1, (length - StickRest) / (StickEdge - StickRest));
        var p = PadOf(pad);
        if (stick == PadStick.Left) p.Left = v;
        else p.Right = v;
        Moved(p, v.Length());
    }

    /// <summary>Feed how far a trigger is pulled, from 0 to 1 (the engine does this; tests can too).</summary>
    /// <param name="trigger">The left or the right trigger.</param>
    /// <param name="raw">How far.</param>
    /// <param name="pad">Which gamepad.</param>
    public void SetTrigger(PadButton trigger, float raw, uint pad = 0)
    {
        var v = Math.Clamp((raw - TriggerRest) / (1 - TriggerRest), 0, 1);
        var p = PadOf(pad);
        if (trigger == PadButton.LeftTrigger) p.LeftTrigger = v;
        else if (trigger == PadButton.RightTrigger) p.RightTrigger = v;
        else return;
        Moved(p, v);
    }

    private void Moved(Pad pad, float far)
    {
        if (far > PressedOver) (_lastPad, UsesPad) = (pad, true);
        Refresh();
    }

    private Pad PadOf(uint id)
    {
        if (!_pads.TryGetValue(id, out var pad)) _pads[id] = pad = new Pad();
        return pad;
    }

    private void AddPad(uint id)
    {
        var pad = PadOf(id);
        if (pad.Handle != 0) return;
        pad.Handle = SDL.OpenGamepad(id);
        if (pad.Handle == 0) Log.Warn($"A gamepad cannot be used: {SDL.GetError()}");
        else Log.Info($"Gamepad: {SDL.GetGamepadName(pad.Handle)}");
    }

    private void RemovePad(uint id)
    {
        if (!_pads.Remove(id, out var pad)) return;
        if (pad.Handle != 0) SDL.CloseGamepad(pad.Handle);
        if (_lastPad == pad) (_lastPad, UsesPad) = (null, false);
        Refresh();
    }

    /// <summary>One axis at a time is what SDL tells, but how far a stick is pushed takes both.</summary>
    private void MoveAxis(uint id, SDL.GamepadAxis axis, short value)
    {
        var far = Math.Clamp(value / 32767f, -1, 1);
        if (axis is SDL.GamepadAxis.LeftTrigger or SDL.GamepadAxis.RightTrigger)
        {
            SetTrigger(axis == SDL.GamepadAxis.LeftTrigger ? PadButton.LeftTrigger : PadButton.RightTrigger, far, id);
            return;
        }
        var handle = PadOf(id).Handle;
        float Now(SDL.GamepadAxis other) => other == axis ? far : handle == 0 ? 0 : Math.Clamp(SDL.GetGamepadAxis(handle, other) / 32767f, -1, 1);
        if (axis is SDL.GamepadAxis.LeftX or SDL.GamepadAxis.LeftY) SetStick(PadStick.Left, new Vector2(Now(SDL.GamepadAxis.LeftX), -Now(SDL.GamepadAxis.LeftY)), id);
        else if (axis is SDL.GamepadAxis.RightX or SDL.GamepadAxis.RightY) SetStick(PadStick.Right, new Vector2(Now(SDL.GamepadAxis.RightX), -Now(SDL.GamepadAxis.RightY)), id);
    }

    private void RefreshPads()
    {
        for (var b = PadButton.South; b <= PadButton.RightStickRight; b++)
        {
            if (b == _spent && HowFar(b) < HeldOver) _spent = PadButton.None;
            var was = _padDown[(int)b];
            var down = Pressed(b) > (was ? HeldOver : PressedOver);
            if (down && !was && b > PadButton.Right && Caught(b))
            {
                _spent = b;
                down = false;
            }
            _padDown[(int)b] = down;
        }
    }

    private void ReleasePads()
    {
        foreach (var pad in _pads.Values)
        {
            Array.Clear(pad.Buttons);
            (pad.Left, pad.Right, pad.LeftTrigger, pad.RightTrigger) = (default, default, 0, 0);
        }
        Array.Clear(_padDown);
    }

    // ---- asking for a key ----

    /// <summary>The next thing pressed is kept for <see cref="TakeCaught"/> and does nothing else: to ask the player for a key.</summary>
    public void Catch() => (_catching, _caught) = (true, null);
    /// <summary>No longer wait for the player to choose a key.</summary>
    public void StopCatching() => (_catching, _caught) = (false, null);
    /// <summary>Whether it waits for the player to press what a control shall be, and gives nothing to the game until then.</summary>
    public bool IsCatching => _catching;

    /// <summary>What was pressed since <see cref="Catch"/>, once.</summary>
    public InputBinding? TakeCaught()
    {
        var caught = _caught;
        _caught = null;
        return caught;
    }

    private bool Caught(InputBinding binding)
    {
        if (!_catching) return false;
        (_catching, _caught) = (false, binding);
        return true;
    }

    /// <summary>What players call it: "Space", "Left mouse", "A". Letters are those of the player's own keyboard, and a gamepad's its own.</summary>
    /// <param name="b">The key, mouse button or gamepad button.</param>
    public string NameOf(InputBinding b)
    {
        if (b.Mouse != MouseButton.None) return b.Mouse switch { MouseButton.Back => "Mouse back", MouseButton.Forward => "Mouse forward", _ => $"{b.Mouse} mouse" };
        if (b.Key != Key.None)
        {
            if (b.Key is Key.Left or Key.Right or Key.Up or Key.Down) return $"{b.Key} arrow";
            return SDL.GetKeyName(SDL.GetKeyFromScancode((SDL.Scancode)b.Key, SDL.Keymod.None, false)) is { Length: > 0 } name ? name : b.Key.ToString();
        }
        if (b.Pad is >= PadButton.South and <= PadButton.North)
        {
            var button = (SDL.GamepadButton)(b.Pad - 1);
            var label = _lastPad is { Handle: not 0 } pad ? SDL.GetGamepadButtonLabel(pad.Handle, button) : SDL.GamepadButtonLabel.Unknown;
            return label != SDL.GamepadButtonLabel.Unknown ? label.ToString() : b.Pad switch { PadButton.South => "A", PadButton.East => "B", PadButton.West => "X", _ => "Y" };
        }
        return b.Pad switch
        {
            PadButton.None => "",
            PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right => $"D-pad {b.Pad.ToString().ToLowerInvariant()}",
            PadButton.LeftStick => "Left stick press",
            PadButton.RightStick => "Right stick press",
            _ => Spaced(b.Pad.ToString()),
        };

        static string Spaced(string name) => string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));
    }
}
