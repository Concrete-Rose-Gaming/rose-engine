# A whole game to take apart

**The Last Lantern** is a small 3D adventure that comes with Rose Editor: a town whose big lamp went out, a bayou with restless spirits, and an old
mill. It takes about twenty minutes to play, and it is an ordinary project. Everything in it can be opened, changed and copied into your own game.

1. **New project**, and choose **The Last Lantern**.
2. Press **Play**. Walk with WASD, talk and open doors with E, and raise the lantern with F.
3. Press F5 to stop, and look around. Its scenes are in **Content**: **title**, **town**, **bayou** and **mill**.

## Where to find what

- **The hearts, coins, speech and pause menu** are one prefab, **Screen**, which every scene has once. Change it, and it changes everywhere. So are the
  player, in **Hero**, the houses, the trees and the spirits.
- **What the player has done** is in `Scene.Progress`, and only the script **Story** knows the names. A door that needs a key, a person who says
  something else later and a coin that stays gone all ask there.
- **Things to use** (people, signs, doors, the lamp) are scripts made from one other script, **Near**. The player's script looks for the closest one, and
  doesn't have to know which kinds there are.
- **What people say** is in the Inspector. Select **Miss Odette**: her **Says** is a list, and the first that fits is said. **When** can be something the
  player has, such as `Mill key`, or that they don't, `!Mill key`.
- **The old haint** is a **Haint** that does more: its script has only what is different.
- **The evening** is a **Daylight** with fog, Camera Effects, and materials that glow. The script **Dawn** turns it into the morning.
- **The gates of the mill** go up while all plates that name them are down. Anything with a **Body** can hold a plate down.

## Things to try

- Give the player more light: select **Hero** in Content, and change **Reach**.
- Put another person in town: copy **Beau** with Ctrl+D, move the copy, and write what they say.
- Hide something: put a use of the **Coin** prefab somewhere hard to get to.
- Add a place: make a scene, drag **Hero**, **Screen** and a camera into it, and give it a **Doorway** back to town. In town, another **Doorway** leads there.

## Something new for it

A chest that opens when somebody touches it, and stays open. Put it on a crate with a **Collider**, and give the crate an animation called `open`:

```csharp
public partial class Chest : Behaviour
{
    public int Coins = 5;

    private string Opened => $"chest {Object.Id} of {Scene.Name}";

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null || Scene.Progress.Get(Opened, false)) return;
        Scene.Progress.Set(Opened, true);
        Scene.Progress.Set("coins", Scene.Progress.Get("coins", 0) + Coins);
        Object.Get<Animations>()?.Play("open");
    }
}
```

The town and its people are made up. Haint blue isn't: along the coast of the American South, porches are painted a pale blue to keep restless spirits
out.
