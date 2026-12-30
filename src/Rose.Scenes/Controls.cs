namespace Rose.Scenes;

/// <summary>Something the player can do, by name, and what does it until the player chooses otherwise.</summary>
/// <param name="Name">What it is called in the project's settings, such as Jump.</param>
/// <param name="Keys">The keys and buttons that do it at first.</param>
public sealed record Control(string Name, IReadOnlyList<InputBinding> Keys)
{
    /// <summary>What every game has, because <see cref="PlayerControl"/> uses them. A project can give them other keys.</summary>
    public static IReadOnlyList<Control> BuiltIn { get; } =
    [
        new("Left", [Key.A, Key.Left, PadButton.LeftStickLeft, PadButton.Left]),
        new("Right", [Key.D, Key.Right, PadButton.LeftStickRight, PadButton.Right]),
        new("Up", [Key.W, Key.Up, PadButton.LeftStickUp, PadButton.Up]),
        new("Down", [Key.S, Key.Down, PadButton.LeftStickDown, PadButton.Down]),
        new("Jump", [Key.Space, PadButton.South]),
        new("Run", [Key.LeftShift, PadButton.West]),
    ];
}

/// <summary>
/// The game's controls. Each is the <see cref="InputButton"/> of the same name, so scripts read
/// <c>Input.Button("Jump")</c> and never know which key it is.
/// </summary>
internal sealed class Controls
{
    private readonly Input _input;
    private readonly List<Control> _asMade = new();
    private readonly Dictionary<string, List<InputBinding>> _now = new(StringComparer.Ordinal);

    public Controls(Input input)
    {
        _input = input;
        Define(Control.BuiltIn);
    }

    /// <summary>Raised when the player changed a key, or went back to how the game was made.</summary>
    public event Action? Changed;

    public bool Has(string name) => _now.ContainsKey(name);

    /// <summary>What the project says. The player's own choices are gone after it.</summary>
    public void Define(IReadOnlyList<Control> controls)
    {
        foreach (var c in _asMade) _input.Button(c.Name).Unbind();
        _asMade.Clear();
        _asMade.AddRange(controls);
        Restore();
    }

    private void Restore()
    {
        _now.Clear();
        foreach (var c in _asMade) _now[c.Name] = c.Keys.ToList();
        Apply();
    }

    public void Reset()
    {
        Restore();
        Changed?.Invoke();
    }

    /// <summary>
    /// The player's choice takes the place of the first key, or of the first thing on a gamepad if it is one. Where another
    /// control had it, that one gets what was there before: no key does two things, and none is lost.
    /// </summary>
    public void Change(string name, InputBinding to)
    {
        if (!_now.TryGetValue(name, out var mine) || to.IsNone) return;
        var at = mine.FindIndex(b => b.IsPad == to.IsPad);
        var old = at >= 0 ? mine[at] : default;
        if (old == to) return;
        foreach (var keys in _now.Values)
        {
            var i = keys.IndexOf(to);
            if (i < 0) continue;
            if (old.IsNone) keys.RemoveAt(i);
            else keys[i] = old;
        }
        if (at >= 0) mine[at] = to;
        else mine.Add(to);
        Apply();
        Changed?.Invoke();
    }

    private void Apply()
    {
        foreach (var (name, keys) in _now)
        {
            var button = _input.Button(name);
            button.Unbind();
            button.Bind(keys.ToArray());
        }
    }

    /// <summary>What to press for it, on what the player is using: keys, or a gamepad.</summary>
    private InputBinding Key(string name)
    {
        var keys = _now[name];
        return keys.Count == 0 ? default : keys[Math.Max(0, keys.FindIndex(b => b.IsPad == _input.UsesPad))];
    }

    /// <summary>
    /// A text with keys in place of names of controls in braces: "Jump with {Jump}". Several go together, as in
    /// "Walk with {Up,Left,Down,Right}": that is WASD, or Left stick.
    /// </summary>
    public string Fill(string text)
    {
        for (var from = text.IndexOf('{'); from >= 0; from = text.IndexOf('{', from))
        {
            var to = text.IndexOf('}', from);
            if (to < 0) break;
            var names = text[(from + 1)..to].Split(',', StringSplitOptions.TrimEntries);
            if (!names.All(_now.ContainsKey)) { from++; continue; }
            var label = Label(names.Select(Key).ToList());
            text = text[..from] + label + text[(to + 1)..];
            from += label.Length;
        }
        return text;
    }

    private string Label(List<InputBinding> keys)
    {
        if (keys.Count > 1)
        {
            if (keys.All(k => k.Pad is >= PadButton.LeftStickUp and <= PadButton.LeftStickRight)) return "Left stick";
            if (keys.All(k => k.Pad is >= PadButton.RightStickUp and <= PadButton.RightStickRight)) return "Right stick";
            if (keys.All(k => k.Pad is >= PadButton.Up and <= PadButton.Right)) return "D-pad";
        }
        var names = keys.Select(k => k.IsNone ? "-" : _input.NameOf(k)).ToList();
        return names.Count > 2 && names.All(n => n.Length == 1) ? string.Concat(names)
            : names.Count > 1 ? $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}" : names[0];
    }

    /// <summary>What the player chose: only controls that are not as the game was made.</summary>
    public IEnumerable<Control> Chosen => _asMade.Where(c => !c.Keys.SequenceEqual(_now[c.Name])).Select(c => new Control(c.Name, _now[c.Name]));

    /// <summary>Choices from before, for controls the game still has.</summary>
    public void Choose(IEnumerable<Control> chosen)
    {
        foreach (var c in chosen)
            if (_now.ContainsKey(c.Name)) _now[c.Name] = c.Keys.ToList();
        Apply();
    }
}
