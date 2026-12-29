namespace Rose;

/// <summary>
/// What can be pressed on a gamepad, by its place, so a game made with one kind works with the others: South is A on an Xbox pad and
/// a cross on a PlayStation one. Triggers count as pressed from half way, and so do the four directions of each stick.
/// </summary>
public enum PadButton : byte
{
    None = 0,
    South, East, West, North, Back, Guide, Start, LeftStick, RightStick, LeftShoulder, RightShoulder, Up, Down, Left, Right,
    LeftTrigger, RightTrigger,
    LeftStickUp, LeftStickDown, LeftStickLeft, LeftStickRight,
    RightStickUp, RightStickDown, RightStickLeft, RightStickRight,
}

public enum PadStick : byte { Left, Right }

/// <summary>One thing the player can press: a key, a mouse button, or something on a gamepad.</summary>
public readonly record struct InputBinding
{
    public Key Key { get; private init; }
    public MouseButton Mouse { get; private init; }
    public PadButton Pad { get; private init; }

    public bool IsNone => this == default;
    public bool IsPad => Pad != PadButton.None;

    public static implicit operator InputBinding(Key key) => new() { Key = key };
    public static implicit operator InputBinding(MouseButton button) => new() { Mouse = button };
    public static implicit operator InputBinding(PadButton button) => new() { Pad = button };

    /// <summary>The way files write it: "Space", "Mouse Left" or "Pad South". <see cref="Input.NameOf"/> is for players.</summary>
    public override string ToString() => Pad != PadButton.None ? $"Pad {Pad}" : Mouse != MouseButton.None ? $"Mouse {Mouse}" : Key.ToString();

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
