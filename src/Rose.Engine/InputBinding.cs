namespace Rose;

/// <summary>
/// What can be pressed on a gamepad, by its place, so a game made with one kind works with the others: South is A on an Xbox pad and
/// a cross on a PlayStation one. Triggers count as pressed from half way, and so do the four directions of each stick.
/// </summary>
public enum PadButton : byte
{
    /// <summary>Nothing.</summary>
    None = 0,
    /// <summary>The lower of the four buttons: A on an Xbox gamepad, the cross on a PlayStation one.</summary>
    South,
    /// <summary>The right of the four buttons: B on an Xbox gamepad, the circle on a PlayStation one.</summary>
    East,
    /// <summary>The left of the four buttons: X on an Xbox gamepad, the square on a PlayStation one.</summary>
    West,
    /// <summary>The upper of the four buttons: Y on an Xbox gamepad, the triangle on a PlayStation one.</summary>
    North,
    /// <summary>The small button on the left: Back, View or Share.</summary>
    Back,
    /// <summary>The button in the middle with the maker's sign. The system often keeps it for itself.</summary>
    Guide,
    /// <summary>The small button on the right: Start, Menu or Options.</summary>
    Start,
    /// <summary>The left stick, pressed in.</summary>
    LeftStick,
    /// <summary>The right stick, pressed in.</summary>
    RightStick,
    /// <summary>The button above the left trigger.</summary>
    LeftShoulder,
    /// <summary>The button above the right trigger.</summary>
    RightShoulder,
    /// <summary>Up on the cross of directions.</summary>
    Up,
    /// <summary>Down on the cross of directions.</summary>
    Down,
    /// <summary>Left on the cross of directions.</summary>
    Left,
    /// <summary>Right on the cross of directions.</summary>
    Right,
    /// <summary>The left trigger, pulled.</summary>
    LeftTrigger,
    /// <summary>The right trigger, pulled.</summary>
    RightTrigger,
    /// <summary>The left stick, pushed up.</summary>
    LeftStickUp,
    /// <summary>The left stick, pushed down.</summary>
    LeftStickDown,
    /// <summary>The left stick, pushed left.</summary>
    LeftStickLeft,
    /// <summary>The left stick, pushed right.</summary>
    LeftStickRight,
    /// <summary>The right stick, pushed up.</summary>
    RightStickUp,
    /// <summary>The right stick, pushed down.</summary>
    RightStickDown,
    /// <summary>The right stick, pushed left.</summary>
    RightStickLeft,
    /// <summary>The right stick, pushed right.</summary>
    RightStickRight,
}

/// <summary>A stick of the gamepad.</summary>
public enum PadStick : byte
{
    /// <summary>The left stick.</summary>
    Left,
    /// <summary>The right stick.</summary>
    Right,
}

/// <summary>One thing the player can press: a key, a mouse button, or something on a gamepad.</summary>
public readonly record struct InputBinding
{
    /// <summary>The key, or None when it is something else.</summary>
    public Key Key { get; private init; }
    /// <summary>The mouse button, or None when it is something else.</summary>
    public MouseButton Mouse { get; private init; }
    /// <summary>What on the gamepad, or None when it is something else.</summary>
    public PadButton Pad { get; private init; }

    /// <summary>Bound to nothing.</summary>
    public bool IsNone => this == default;
    /// <summary>It is something on a gamepad.</summary>
    public bool IsPad => Pad != PadButton.None;

    public static implicit operator InputBinding(Key key) => new() { Key = key };
    public static implicit operator InputBinding(MouseButton button) => new() { Mouse = button };
    public static implicit operator InputBinding(PadButton button) => new() { Pad = button };

    /// <summary>The way files write it: "Space", "Mouse Left" or "Pad South". <see cref="Input.NameOf"/> is for players.</summary>
    public override string ToString() => Pad != PadButton.None ? $"Pad {Pad}" : Mouse != MouseButton.None ? $"Mouse {Mouse}" : Key.ToString();

    /// <summary>Read a binding from the text that <c>ToString</c> makes, such as <c>Space</c>, <c>Mouse Left</c> or <c>Pad South</c>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="binding">What it stands for, when the result is true.</param>
    /// <returns>False when it is none.</returns>
    public static bool TryParse(string text, out InputBinding binding)
    {
        binding = default;
        if (text.StartsWith("Pad ", StringComparison.Ordinal)) { if (Named(text[4..], out PadButton pad)) binding = pad; }
        else if (text.StartsWith("Mouse ", StringComparison.Ordinal)) { if (Named(text[6..], out MouseButton mouse)) binding = mouse; }
        else if (Named(text, out Key key)) binding = key;
        return !binding.IsNone;

        // Enum.TryParse takes numbers as well, which mean nothing here.
        static bool Named<T>(string name, out T value) where T : struct, Enum => Enum.TryParse(name, out value) && value.ToString() == name;
    }
}
