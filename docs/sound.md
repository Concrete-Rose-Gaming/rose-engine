# Sound and music

Drop WAV, OGG, MP3 or FLAC files on the window, and they appear in **Content**. Double-click one to hear it.

## Without a script

- A **Sound Source** plays a sound when the scene starts. Drag a sound into the scene to make one.
- For music, set its **Bus** to **Music** and tick **Loop**. Music goes on into the next scene if that scene asks for the same, and fades over if not.
- Tick **InWorld**, and it comes from where the object is: quieter further away.
- **Player Control** has a **JumpSound**, and a **Button** a sound for being pressed.

## In a script

```csharp
public partial class Bell : Behaviour
{
    public AssetId Ring;
    public AssetId Theme;

    public override void Start() => Audio.PlayMusic(Theme); // fades over from the music before it

    public override void OnTouch(SceneObject other)
    {
        Audio.Play(Ring, pitch: 1.1f);
        Audio.PlayAt(Ring, Object.Position, reach: 800); // from a place in the scene
    }
}
```

## How loud

There are three kinds of sound: effects, music and the interface. Each has a volume, and `Audio.MasterVolume` is over all of them. A **Slider** whose
**Controls** is **Volume**, **MusicVolume** or **EffectsVolume** lets the player set it, and what they chose is kept for the next time. A script does it with
`Audio.SetVolume(SoundBus.Music, 0.5f)`.
