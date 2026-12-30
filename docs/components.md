# Every component

What the engine brings along, and what can be set in each. Yours come beside them: see [Scripts](scripts.md).

## What is seen

### Sprite

A picture or animated sprite. With no picture chosen it is a plain coloured rectangle.

- **Picture**: A PNG or Aseprite file in Content. Leave empty for a plain rectangle.
- **Size**: Width and height when there is no picture.
- **Color**: Multiplies the picture's colours; the last number is how solid it is.
- **Layer**: Higher layers are drawn over lower ones.
- **FlipX**: Draws it the other way around, left and right.
- **Animation**: The animation to play: a tag in the Aseprite file. Empty plays every frame.
- **MovingAnimation**: The animation while it is moving, if it has one of its own.
- **FastAnimation**: The animation while it goes at least as fast as **FastSpeed**, such as running.
- **FastSpeed**: In units per second.
- **AirAnimation**: The animation while it jumps or falls. It is played once, and stays at its end until it lands.

### Shape3D

A simple solid shape, one unit big before the object's scale: for blocking out a 3D scene.

- **Shape**: Box, Ball, Cylinder, Cone, Ramp or Ground.
- **Material**: What it is made of, from Content. It then takes the place of the three below.
- **Color**: Its colour. The last number is how solid it is: below 1 what is behind shows through.
- **Roughness**: Used by scenes with realistic light.
- **Metallic**: Used by scenes with realistic light.

### Model3D

An animated 3D model from a glTF file in Content.

- **Model**: A .glb or .gltf file in Content.
- **Color**: Its colour. The last number is how solid it is: below 1 what is behind shows through.
- **Material**: What it is made of, from Content, in place of all the materials in its file.
- **Parts**: Other materials for some of its parts.
- **Animation**: The clip to play. Empty stands still.
- **MovingAnimation**: The clip while it is moving, if it has one of its own.
- **FastAnimation**: The clip while it goes at least as fast as **FastSpeed**, such as running.
- **FastSpeed**: In units per second.
- **AirAnimation**: The clip while it jumps or falls. It is played once, and stays at its end until it lands.
- **FadeTime**: How many seconds it takes to go over from one clip into another. 0 is at once.

### Label

Text in the scene: a sign, a name over a head. In 3D it always faces the player and shows in front of everything.

- **Text**: What it says. {Jump} in it shows the key for that control.
- **Font**: A .ttf or .otf file in Content. Leave empty for the engine's own font.
- **Size**: How high a line of letters is. Around 32 suits a 2D scene, around 0.5 a 3D one.
- **Color**: Its colour. The last number is how solid it is.
- **Align**: How the lines of longer text line up with each other.
- **Wrap**: Where a line goes on in the next. 0 never breaks a line by itself.
- **Layer**: Higher layers are drawn over lower ones.

### Game Camera

What the player sees through. The first one that fills the window is used. See [Cameras](cameras.md).

- **ViewHeight**: 2D: how many units fit from the bottom of the window to the top. Smaller is closer.
- **FieldOfView**: 3D: how wide it sees, in degrees from bottom to top.
- **Follow**: The name of an object to keep in view. It keeps the distance it starts with in 3D, and centres in 2D.
- **Softness**: 0 sticks to what it follows; higher trails behind more softly.
- **ShowsOn**: **Window**: the player looks through it. **Pictures**: it is seen only where a **Camera Picture** in the scene shows it, as on a television.
- **Part**: The part of the window it fills, from 0 to 1: left, bottom, width and height.
- **PictureSize**: How many pixels a Camera Picture of it has, across and up. More is sharper and takes longer to draw.
- **PlayerTurns**: 3D: the player turns it around what it follows, with the mouse or the right stick of a gamepad.
- **Distance**: For **PlayerTurns**: how far it stays from what it follows, in units, if no wall is in the way. 0 looks out of its eyes.
- **LookHeight**: For **PlayerTurns**: how far above the place of what it follows it looks, in units: at the height of its eyes.
- **TurnSpeed**: For **PlayerTurns**: how fast it turns. 2 is twice as fast.

### Camera Picture

Shows what a camera of the scene sees, as a television or a map on a table does. It is flat and has the camera's proportions: one unit high in a 3D scene, and as big as the camera's picture in a 2D one.

- **Camera**: The name of the object with the Game Camera. It shows nothing while that is switched off.
- **Layer**: 2D: higher layers are drawn over lower ones.

### Particles

Many small pictures that come out of the object, drift and go: fire, smoke, sparks, snow. They leave along its up direction, so turn the object to aim them. See [Particles](particles.md).

- **Picture**: A PNG file in Content. Leave empty for a soft dot.
- **On**: Off lets no more out. Those that are out already go on.
- **Rate**: How many come out in a second.
- **Burst**: How many come out at once when it starts: for a bang, with a Rate of 0.
- **StartFull**: When it starts, it is as if it had been on for a while: for snow and fog, which are there already.
- **Life**: How long each one lasts, in seconds.
- **Variety**: How much they differ from each other in how long they last, how fast and how big they are.
- **Area**: They come out anywhere in a box of this size. 0, 0, 0 is one point.
- **Speed**: How fast they come out, in units per second. Around 150 suits a 2D scene, around 2 a 3D one.
- **Spread**: How far from straight up they may go, in degrees. 0 is a jet, 180 is every way.
- **Gravity**: How fast they fall, in units per second per second. Below 0 they rise.
- **Drag**: How soon the air stops them. 0 is not at all.
- **Turning**: Degrees per second. Each one turns this way or the other.
- **Size**: How big they are when they come out.
- **EndSize**: How big they are when they go.
- **Color**: Their colour when they come out. The last number is how solid they are.
- **EndColor**: Their colour when they go.
- **Shine**: They add their light to what is behind them, as fire, sparks and magic do. Smoke and snow cover it.
- **StayBehind**: They stay where they came out when the object moves on, as smoke does. Off, they move and turn with it.
- **RemoveWhenDone**: Takes the object out of the scene when the last one is gone and no more come. For a bang that a script spawns.
- **Layer**: 2D: higher layers are drawn over lower ones.

### Camera Effects

Changes the whole picture of the camera on the same object: glow, colours, darker corners. Texts, buttons and menus on the screen stay as they are.

- **Glow**: How much light spills over from what is bright. 0 is none.
- **GlowFrom**: How bright something has to be to glow. In a 3D scene with realistic light, materials with a **GlowStrength** and strong highlights always do; at 1 nothing else does.
- **GlowSize**: How far the glow reaches.
- **Brightness**: 1 changes nothing.
- **Contrast**: 1 changes nothing. More makes dark darker and bright brighter.
- **Saturation**: 0 is black and white, 1 changes nothing, and more makes colours stronger.
- **Tint**: Multiplies every colour: a little orange for an evening, blue for a night.
- **Corners**: How much the corners turn into the colour below. 0 is not at all.
- **CornerColor**: That colour.

### Daylight

The light of a 3D scene when it is not a bright day: an evening, a night, fog. The first one that is switched on counts. Where the sun stands is a setting of the scene: click an empty place in it.

- **SunColor**: The colour of the sun, or the moon. Used by scenes with realistic light, as are the four below.
- **SunStrength**: 1 is a bright day, 0.3 the light of the moon in a film. 0 is no sun and no shadows.
- **SkyColor**: The colour of the light from above, which reaches the shade too.
- **GroundColor**: The colour of the light that comes back from the ground.
- **SkyStrength**: How strong the light from the sky and the ground is. 1 is a bright day.
- **FogFrom**: How far from the camera fog begins, in units. It has the colour of the scene's background.
- **FogTo**: How far from the camera there is only fog. 0 is no fog.

### Picture Shader

Changes the whole picture of the camera on the same object with a shader of your own. Several are done one after another, in their order on the object, before its Camera Effects. See [Shaders of your own](shaders.md).

- **Shader**: A .frag.hlsl file in Content.
- **Amount**: How much of it there is. At 0 it is left out.
- **Color**: For the shader to use as it likes.
- **Numbers**: For the shader to use as it likes.
- **Picture**: A picture for the shader to use, such as noise or scratches. It repeats.

## What moves

### Player Control

Lets the player move the object with the keys or a gamepad, by the controls Left, Right, Up, Down, Jump and Run of the project. Stops at solid colliders if it has one of its own, walks up slopes, and pushes what has a **Body**. Moving ground takes it along. See [Walking and jumping](moving.md).

- **Style**: **TopDown** walks in every direction. **Platformer** runs left and right, jumps and falls.
- **Speed**: Units per second. Around 250 suits a 2D scene, around 5 a 3D one.
- **RunSpeed**: The speed while Run is held. 0: it does not run.
- **SpeedUpTime**: How many seconds it takes to get up to its speed, and to stop. 0 is at once.
- **JumpHeight**: How high a jump goes, in units. Used by the platformer style and in 3D.
- **Jumps**: How many jumps it has before it has to land: 2 for a double jump.
- **ShortJumps**: Letting go of Jump early makes a lower jump.
- **AirControl**: How well it can be steered in the air. 1 is as on the ground, 0 not at all.
- **Gravity**: How fast it falls, in units per second per second. Used by the platformer style and in 3D.
- **StepHeight**: It goes up and down steps that are no higher than this, in units, as if they were not there. Around 0.3 suits a 3D scene.
- **ByCamera**: 3D: Up is away from the camera, whichever way that looks. Off, it is always the same way.
- **TurnTime**: 3D: how many seconds it takes to turn around to the way it walks. 0 is at once.
- **JumpSound**: Played at each jump. Leave empty for none.

### Spin

Turns all the time.

- **Speed**: Degrees per second around each axis. In 2D only z shows.

### Animations

Moves, turns, grows and colours its object and what hangs on it, over time. The clips are made in the editor's Animation panel; a script starts one with `Object.Get<Animations>()!.Play("open")`. Movement comes on top of the object's own place, so every copy of a coin bobs where it stands, and a script can still walk an object that is animated.

- **StartWith**: The clip that plays by itself when the scene starts. Empty: none, until a script plays one.
- **WhilePaused**: Goes on while a menu makes the game stand still: for animations of the menu itself.
- **Clips**: Its clips. The **Animation** panel makes them.

### Body

Lets physics move the object: it falls, tumbles, bounces, and is pushed by others. It needs a solid **Collider**, on itself or on what hangs on it. Leave it off walls and floors, which stay where they are, and off things that **Player Control** or a script moves.

- **Mass**: A player pushes 1 at walking pace, 2 at half of that. A heavy thing shoves a light one aside.
- **Weight**: How strongly it falls. 1 is normal, 0 floats: use that for things seen from above.
- **Bounce**: 0 lands dead, 1 bounces back up to where it came from.
- **Friction**: How well it grips what it slides over. 0 is ice.
- **Drag**: How quickly it slows down by itself, in air or seen from above. 0 never does, 5 stops in about a second.
- **Tumbles**: Whether it can tip over and roll.
- **Velocity**: Units per second. What it starts with, and while playing, how fast it goes.

## Colliders

More about them in [Colliders and physics](collision.md). All have an **Offset**, where the middle is counted from the object's, and **Solid**: it stops moving
objects. Turn that off for things to touch or walk into, like coins.

### Box Collider

A box: walls, floors, crates, and with the object turned, ramps.

- **Size**: Before the object's scale. In 2D only x and y count.

### Ball Collider

A ball, or in 2D a circle.

- **Radius**: Before the object's scale. A ball stays round: the largest side of the scale counts.

### Capsule Collider

An upright post with round ends. It slips past corners and over small steps, which suits people and animals.

- **Radius**: Before the object's scale.
- **Height**: From end to end, with the round ends. Before the object's scale.

### Ramp Collider

A box with a sloping top, which can be walked up: it climbs forwards, like the Ramp shape, and in 2D to the right.

- **Size**: Before the object's scale. In 2D only x and y count.

## On the screen

More about them in [Text, buttons and menus](text-and-menus.md). All but the menu have a **Spot**, the part of the screen or of the parent that they keep to,
and a **Layer**: higher ones are drawn over lower ones.

### Screen Text

Text on the screen: a score, a title, a hint. In a script, `Object.Get<ScreenText>()!.Text = "Coins: 3"`.

- **Text**: What it says. {Jump} in it shows the key for that control.
- **Font**: A .ttf or .otf file in Content. Leave empty for the engine's own font.
- **Size**: How high a line of letters is, on a screen that counts as 720 high.
- **Color**: Its colour. The last number is how solid it is.
- **Align**: How the lines of longer text line up with each other.
- **Wrap**: Where a line goes on in the next. 0 never breaks a line by itself.

### Button

Something to press on the screen, with the mouse, or with the arrow keys and Enter in a menu. It can open menus and change scenes by itself; scripts on the same object are told in `OnPress`.

- **Text**: What it says. {Jump} in it shows the key for that control.
- **Does**: What happens when it is pressed. **Nothing** leaves it to a script.
- **Target**: The name of the menu or scene, if what it does needs one. For a saved game it can be empty: only a game with several needs names. To change a key it is the name of the control.
- **Size**: Width and height on a screen that counts as 720 high.
- **Color**: Its colour. The last number is how solid it is.
- **LitColor**: Its colour while it is pointed at, or chosen with the keyboard.
- **Picture**: A PNG file in Content, stretched to the size. Leave empty for a plain box.
- **TextColor**: The colour of its text.
- **TextSize**: How high a line of letters is.
- **Font**: A .ttf or .otf file in Content. Leave empty for the engine's own font.
- **Sound**: Played when it is pressed. Leave empty for none.
- **SavedText**: What it says for a moment once it has saved the game.
- **WaitingText**: What it says while it waits for the player to press a new key.
- **ConnectingText**: What it says while the game goes online.

### Text Box

A line of text that the player can type: a name, a chat. They click it, and are done with Enter, which scripts are told in `OnEnter`, or with
Escape. Meanwhile the keyboard does nothing else.

- **Text**: What is in it. Scripts can read and change it.
- **Hint**: Shown faintly while it is empty: what to type here.
- **MaxLength**: The most letters that fit.
- **Holds**: What the buttons that [go online](online.md) take from it, without a script: the player's name, a password, or the code of a friend's room. A password shows as dots.
- **Size**: Width and height on a screen that counts as 720 high.
- **Color**: Its colour. The last number is how solid it is.
- **LitColor**: The colour of its edge while the player types in it, or points at it.
- **TextColor**: The colour of its text.
- **TextSize**: How high a line of letters is.
- **Font**: A .ttf or .otf file in Content. Leave empty for the engine's own font.

### Slider

A bar that is part full. The player can drag it, or it only shows something, like health. Scripts set and read **Value**, and are told in `OnSlide` when the player moves it.

- **Value**: How far it is, from 0 to 1.
- **PlayerMovesIt**: Turn it off for a bar that only shows something, like health.
- **Controls**: The loudness it sets by itself.
- **Size**: Width and height on a screen that counts as 720 high.
- **Color**: Its colour. The last number is how solid it is.
- **FullColor**: The colour of the full part.
- **LitColor**: The full part's colour while it is pointed at, or chosen with the keyboard.

### Panel

A coloured box or a picture on the screen: behind text, or as a background.

- **Size**: Width and height on a screen that counts as 720 high. 0 fills the screen that way, or what it hangs on.
- **Color**: The last number is how solid it is. A picture's colours are multiplied by it.
- **Picture**: A PNG file in Content, stretched to the size. Leave empty for a plain box.

### Menu

A menu: the things of the screen that hang on its object show only while it is open. Buttons and `Scene.OpenMenu` open it by the object's name, and Escape can.

- **Escape**: Escape opens it, and closes it again: a pause menu.
- **OpenAtStart**: It is open when the scene starts: a title screen.
- **Pauses**: The game stands still while it is open.
- **Shade**: Drawn over the game, behind the menu. The last number is how solid it is; 0 is none.

## Sound

### Sound Source

Makes a sound: by itself when the game starts, or when a script calls `Play`. On the Music bus it is the game's music, which goes on into the next scene when that scene asks for the same.

- **Sound**: A WAV, OGG, MP3 or FLAC file in Content.
- **Bus**: What it counts as. Each has a volume of its own that a script can set with Audio.SetVolume. Music fades over from the music before it.
- **Volume**: 1 is as loud as it was recorded.
- **Pitch**: 2 is an octave higher and twice as fast.
- **PitchVariation**: Changes the pitch by up to this much each time, so a repeated sound does not tire. 0.1 is plenty.
- **Loop**: Starts over when it ends.
- **PlayOnStart**: Play it when the scene starts. Otherwise a script plays it.
- **InWorld**: Comes from where the object is: quieter further from the camera, and from its side.
- **Reach**: In the world: how far away it can still be heard. 0 is 1200 in a 2D scene and 30 in a 3D one.

## Players

### Player Start

A place where players come into the game. When the game starts, the player gets a copy of a prefab here, which belongs to them: a script on it finds
them as `Player`. A scene without a Player Start is played with whatever you put into it yourself.

- **Prefab**: the name of the prefab that a player gets.

### Online

For what everybody sees the same: players, monsters, doors, what lies around to be taken. In a game for one player it changes nothing.
[Games online](online.md) says how to use it.

- **Everywhere**: All players know of it, wherever they are. For what has no place, such as the score or the weather, in a game whose settings say how far players see.
