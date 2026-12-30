-- Puts the player, or a crate, back at the start after a fall.
local Respawn = Script {
    FallLimit = Field(-600, { Tip = "Lower than this counts as fallen." }),
}

function Respawn:Start()
    self.start, self.turn = self.Object.Position, self.Object.Rotation
end

function Respawn:FixedUpdate(seconds)
    if self.Object.Position.Y < self.FallLimit then self:GoBack() end
end

function Respawn:GoBack()
    self.Object.Position, self.Object.Rotation = self.start, self.turn
    -- What physics moves would go on falling as fast as before.
    local body = self.Object:Get(Body)
    if body then body.Velocity = Vector3.Zero end
end

return Respawn
