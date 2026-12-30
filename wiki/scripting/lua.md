# The Lua you need

Lua is a small language, and scripts need little of it. This page is that part. [Scripts in Lua](../../docs/lua.md) explains what the engine adds.

## Everything at once

```lua
local Lesson = Script {
    -- What is in this table shows in the Inspector. Each has a name, and what it begins with.
    Lives = Whole(3),            -- a whole number
    Speed = 2.5,                 -- any number
    Awake = true,                -- yes or no
    Greeting = "Hello",          -- text
    Place = Vector3(1, 2, 0),    -- three numbers: x, y and z
}

function Lesson:Start()
    -- A choice.
    if self.Lives > 1 and self.Awake then
        print("ready")
    elseif self.Lives == 1 then
        print("careful")
    else
        print("over")
    end

    -- Many of a kind go into a table. The first is number 1.
    local bag = { "rope", "lamp" }
    table.insert(bag, "map")
    table.remove(bag, 1)
    print(#bag .. " things, first the " .. bag[1]) -- 2 things, first the lamp

    -- Again and again.
    for i = 1, 3 do print("number " .. i) end -- 1, 2, 3
    for _, thing in ipairs(bag) do print(thing) end

    -- Your own functions.
    self:Say("friend")
    self.Lives = self:Half(self.Lives)
end

-- Does something, and gives nothing back.
function Lesson:Say(who)
    print(self.Greeting .. ", " .. who)
end

-- Gives a number back.
function Lesson:Half(number)
    return math.floor(number / 2) -- 3 / 2 is 1.5, and floor makes it 1
end

return Lesson
```

`self` is this script on this object. The table at the top is for the Inspector. Whatever else the script should remember, put into `self` too, such as
`self.wait = 0`. A `local` inside a function is forgotten at its end.

## Things by name

A table also finds what belongs to a word.

```lua
local PriceList = Script {}

local prices = { sword = 30, potion = 5 }

function PriceList:PriceOf(thing)
    return prices[thing] or 0 -- 0 for what is not there
end

function PriceList:Start()
    prices.shield = 20
    for thing, price in pairs(prices) do print(thing .. ": " .. price) end -- in any order
end

return PriceList
```

## Something that may not be there

`self.Scene:Find` and `self.Object:Get` give `nil` when there is nothing. Using that stops the script with an error, so ask first:

```lua
local Careful = Script {}

function Careful:Start()
    -- Only if it is there.
    local player = self.Scene:Find("Player")
    if player then print("the player is at", player.Position) end

    -- One thing or another.
    print("the player is called " .. (player and player.Name or "nobody"))

    -- Surely there: no question. The script stops here if it is not.
    self.Object:Get(Sprite).FlipX = true
end

return Careful
```

## Choosing from a few

```lua
local Moody = Script {
    Mood = Field("Calm", { Tip = "Calm, Angry or Asleep." }),
}

local colors = {
    Angry = Vector4(1, 0.3, 0.3, 1),
    Asleep = Vector4(0.5, 0.5, 0.8, 1),
}

function Moody:Start()
    self.Object:Get(Sprite).Color = colors[self.Mood] or Vector4.One -- everything else
end

return Moody
```

A list of your own to choose from in the Inspector takes C#. Those of the engine work here too, such as `Key.Space`.

## Small things that trip people up

- A colon calls something, a dot reads it: `self.Object:Destroy()`, but `self.Object.Position`.
- `=` puts something in, `==` asks whether two are the same, and `~=` whether they are not.
- Counting starts at 1, not 0.
- `..` joins texts. `+` is for numbers.
- 0 and `""` count as yes. Only `false` and `nil` are no.
- A place, a size and a colour change as a whole: `self.Object.Position = Vector3(5, 0, 0)`, not `self.Object.Position.X = 5`.
- Values go in by their order, so write `nil` for one to leave out: `self.Audio:Play(self.Sound, nil, 0.5)` sets the volume, which is third.
- Capitals count: `Object.position` is not `Object.Position`.
- A `local` function or table has to stand above what uses it.
- The last line returns the script, and the file has its name.

If you know C#, [this table](csharp.md#if-you-know-lua) has the two side by side.
