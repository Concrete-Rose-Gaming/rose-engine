using System.Runtime.InteropServices;
using SDL3;

namespace Rose;

/// <summary>What was typed: text, or a key that edits.</summary>
/// <param name="Text">The letters, or empty.</param>
/// <param name="Key">The key, such as Backspace, or None for text.</param>
public readonly record struct Typed(string Text, Key Key);

public sealed partial class Input
{
    private readonly Queue<Typed> _typed = new();

    /// <summary>The keyboard writes text now, and does nothing else: no key presses a <see cref="Button"/> or moves an <see cref="Axis2D"/>.</summary>
    public bool IsTyping { get; private set; }

    /// <summary>From now on what the player types comes out of <see cref="TakeTyped"/>.</summary>
    public void StartTyping()
    {
        if (IsTyping) return;
        ReleaseAll(); // the key that led here is still down, and its release may never matter
        _typed.Clear();
        IsTyping = true;
    }

    /// <summary>Stop taking typed text. Keys are for the game again.</summary>
    public void StopTyping() => IsTyping = false;

    /// <summary>What was typed since <see cref="StartTyping"/>, one at a time.</summary>
    /// <param name="typed">The next piece, when the result is true.</param>
    public bool TakeTyped(out Typed typed) => _typed.TryDequeue(out typed);

    /// <summary>Feed typed text (the engine does this; tests can too).</summary>
    /// <param name="text">What was typed.</param>
    public void Type(string text)
    {
        if (IsTyping) _typed.Enqueue(new Typed(text, Key.None));
    }

    /// <summary>While text is typed, keys that are held come again and again, as in every program.</summary>
    private void Typing(in SDL.Event e)
    {
        if ((SDL.EventType)e.Type == SDL.EventType.TextInput) Type(Marshal.PtrToStringUTF8(e.Text.Text) ?? "");
        else if ((e.Key.Mod & (SDL.Keymod.Ctrl | SDL.Keymod.GUI)) != 0 && (Key)e.Key.Scancode == Key.V) Type(SDL.GetClipboardText().ReplaceLineEndings(" "));
        else SetKey((Key)e.Key.Scancode, true);
    }
}
