# Finding out what is wrong

## Messages

The **Console** has the errors of your scripts and what they write with `Log.Info`, `Log.Warn` and `Log.Error`. Click a message that names a
script, and the script opens at that line. The ticks above it hide a kind of message.

## Stopping the moment

**Pause** (F6) makes the game stand still. Click things in the picture to look into them: the Inspector shows every field, and under **Remembers** what
a script keeps to itself. **Step** goes on by one frame.

You can change things while the game is played, to try something out. None of it is kept.

## Seeing what a script thinks

```csharp
public partial class Watcher : Behaviour
{
    public float Reach = 200;

    public override void Update(float seconds)
    {
        var player = Scene.Find("Player");
        if (player is null) return;
        var distance = Vector3.Distance(Object.WorldPosition, player.WorldPosition);

        Debug.Value("distance", distance);                        // a number in the corner
        Debug.Line(Object.WorldPosition, player.WorldPosition);   // for this frame
        Debug.Circle(Object.WorldPosition, Reach, seconds: 2);    // stays for two seconds
        Debug.Text(Object.WorldPosition, distance < Reach ? "I see you" : "zzz");
    }
}
```

Only the editor shows them, so they can stay in the script when the game is finished. **View > Colliders while playing** shows what things bump into.

## When everything ends at once

An error in a script stops only that component. If a whole game ends, it leaves a report behind, with the error, where in which script it
happened, the computer it ran on, and the last things it logged. Your own user name is left out of it, and nothing is sent anywhere.

- **A game you gave to somebody** keeps its reports in `Logs`, in the player's own folder: `%APPDATA%\Rose\` and the game's name on Windows,
  `~/.local/share/Rose/` on Linux, `~/Library/Application Support/Rose/` on a Mac. It tells the player where. Write a mail address or a
  web page into **Project > Settings > Problems go to**, and it also says where to send the report.
- **A server** keeps them in `Logs` beside it.
- `log.txt` there has everything from the last time, also when nothing broke. `log before.txt` is from the time before.
- **Rose Editor** says so in the Console when it ended suddenly the last time.

Changes to a scene that you did not save are not lost with the editor. They are kept every 20 seconds, and before the game plays, and the editor offers
them when you open the project again. So a script that never ends costs you nothing: close the editor, open it again, and mend the script.

## When it is slow

The **Speed** panel shows how long each frame of the played game takes, and which kind of component it goes to. A game that runs at 60 pictures a
second has 16.7 milliseconds for each: the red line. Click a bar that stands out, and the game pauses and the panel shows that one frame.

- Much **Rendering**: fewer different pictures, models and materials, or a smaller window.
- Much **Physics**: fewer things with a **Body**.
- One of your scripts at the top: look things up once, in `Start`, and not in every `Update`.
- Much new memory: do not make lists and texts in every `Update`.
