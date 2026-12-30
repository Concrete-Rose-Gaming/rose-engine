# Answers

Things that go wrong for nearly everybody once, and what is behind them.

## Things don't touch

- **`OnTouch` is never called.** Both objects need a **Collider**. **View > Colliders while playing** shows where they are.
- **The player stops at a coin.** Take the tick off **Solid** on the coin's collider.
- **It goes through walls.** Setting `Object.Position` puts something there at once. Use `Object.Move` or `Object.Walk`, in `FixedUpdate`.
- **A 3D model has no walls.** Models don't collide by their own shape. Put boxes and ramps on it.
- **A thing with a Body falls through everything.** It needs a solid collider as well.

## A script doesn't do what it should

- **It isn't in + Add component.** It, or another script, has an error, and the editor goes on with the last ones that worked. See the **Console**.
- **Its value in the Inspector is not the one in the code.** The scene remembers the value from when you added it. The one in the code is for new ones.
- **`Scene.Find` gives null.** It leaves out what is switched off, and names have to match to the letter. `Scene.FindTemplate` also finds what is switched off.
- **`Scene.Spawn` says there is no such prefab.** It wants the prefab's name in **Content**, not the name of an object in the scene.
- **It moves faster on another computer.** Multiply by `seconds`.
- **A press is missed.** Use `TakePress()` and not `IsDown` for a jump or a shot. Only one script gets each press.
- **It forgets everything when I press Stop.** That is on purpose: what changes during play is not kept.
- **After renaming a field its values are gone.** Write `[DataWas("OldName")]` before it. They come back, as long as you have not saved the scene since.

## Pictures and models

- **Something isn't there.** In 2D, look at its **Layer** first. Is the tick beside its name on? Is it in front of the camera?
- **My model is tiny, or huge.** Set the **Scale** of its object. Many models are made in centimetres.
- **My model stands still.** Write the name of one of its clips into **Animation**. A click on the model in **Content** shows them.

## Online

- **Friends can't connect.** Open port 7777 for TCP and UDP in the router and the firewall. [This page](servers/raspberry-pi.md#if-a-player-cant-connect) goes through
  it step by step, whatever computer the server is.
- **"Another version".** The game and the server have to be exported from the same scenes and scripts. Export both again.
- **Everybody sees something different.** What all should share needs an **Online** component, and fields of your own need `[Shared]`.

## About the engine

- **What can I make games for?** Windows, Linux and Mac. There is nothing for phones, consoles or the web.
- **Do I need to install .NET?** Not for Rose Editor or for playing. Only for [the engine in C#](engine/index.md).
- **Where is my project?** It is an ordinary folder with text files, made for Git. See [Keeping your work safe](../docs/exporting.md#keeping-your-work-safe).
- **It crashed.** [Finding out what is wrong](../docs/debugging.md) says where the report is. Changes you had not saved are offered to you when you open the project again.

Something else? Search at the top of the page, or [open an issue](https://github.com/Concrete-Rose-Gaming/rose-engine/issues).
