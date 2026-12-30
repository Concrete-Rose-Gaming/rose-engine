-- Puts a player who fell off the island back at the start.
local Respawn = Script {
    FallLimit = Field(-10, { Tip = "Lower than this counts as fallen." }),
}

function Respawn:Start()
    self.start = self.Object.Position
end

function Respawn:FixedUpdate(seconds)
    if self.Object.Position.Y < self.FallLimit then self.Object.Position = self.start end
end

return Respawn
