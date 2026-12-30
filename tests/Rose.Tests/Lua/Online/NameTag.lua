-- Shows whose character this is.
local NameTag = Script {}

-- Only to look at, so it runs with every player and not on the server.
NameTag.RunsOn = RunsOn.Players

function NameTag:Update(seconds)
    local player = self.Player
    self.Object:Get(Label).Text = player and not player.IsMe and player.Name or ""
end

return NameTag
