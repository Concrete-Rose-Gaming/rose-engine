-- Goes back and forth, and sends a player it touches back to the start.
local Patrol = Script {
    Distance = Field(Vector3(200, 0, 0), { Tip = "How far it goes from where it stands in the scene." }),
    Seconds = Field(3, { Tip = "How long it takes to go there and back.", Min = 0.1, Max = 60 }),
}

function Patrol:Start()
    self.start = self.Object.Position
    self.time = 0
end

function Patrol:FixedUpdate(seconds)
    self.time = self.time + seconds
    local way = (1 - math.cos(self.time / self.Seconds * math.pi * 2)) / 2 -- 0 to 1 and back, slowing at the ends
    self.Object.Position = self.start + self.Distance * way
end

function Patrol:OnTouch(other)
    local respawn = other:Get(Respawn)
    if respawn then respawn:GoBack() end
end

return Patrol
