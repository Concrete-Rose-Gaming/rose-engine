# Input and sound

## Input

Name what the player can do once, in `Init`, and bind as many keys to it as you like. Reading it is the same for a key, a mouse button and a gamepad.

```csharp
public sealed class Controls
{
    private InputAxis2D _move = null!;
    private InputButton _wave = null!;

    public void Init(GameContext context)
    {
        _move = context.Input.Axis2D("Move")
            .Bind(Key.A, Key.D, Key.S, Key.W)
            .Bind(Key.Left, Key.Right, Key.Down, Key.Up)
            .Bind(PadStick.Left);
        _wave = context.Input.Button("Wave").Bind(Key.Space, PadButton.South);
    }

    public void FixedUpdate()
    {
        if (_wave.TakePress()) Log.Info("Hello!");
        var way = _move.Value; // no longer than 1, also on a diagonal
    }
}
```

- `TakePress` is true once for each press. A press is kept until a step takes it, so a quick tap between two steps is not lost.
- `IsDown` is held right now, and `Value` how far, for a stick or a trigger.
- Keys are places on the keyboard: `Key.W` is the same place on a French one, where it says Z.
- `Input.Pointer` is the mouse in pixels from the top left, `TakeWheel` how far the wheel was turned. `HoldsMouse` hides the pointer, for turning a camera with
  `MouseMoved`.
- `StartTyping` and `TakeTyped` are for text. Keys that the developer tools take never reach the game.

## Sound

```csharp
public sealed class Sounds(GameContext context, AssetId theme, AssetId bark)
{
    public void Begin() => context.Audio.PlayMusic(theme, fade: 2);

    public void Bark(Vector3 dog, Vector3 ears)
    {
        context.Audio.Listener = new Listener(ears, Vector3.UnitX, Flat: false);
        context.Audio.PlayAt(bark, dog, reach: 30);
    }

    public void Quieter() => context.Audio.SetVolume(SoundBus.Music, 0.4f);
}
```

`Play` gives back a [`Playing`](xref:Rose.Playing), to stop the sound or change it later. It is safe to use after the sound has ended. Up to 64 are heard at once; after that a new
one takes the place of the oldest short one. On a computer without speakers all of it works, unheard.
