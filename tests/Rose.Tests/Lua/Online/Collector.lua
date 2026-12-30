-- What a player has collected. It is on the Player prefab, so everybody has one of their own.
local Collector = Script {
    -- Shared: the server changes it, and all players get to know.
    Coins = Whole(0, { Shared = true }),
}

local colors = { Vector4(1, 1, 1, 1), Vector4(1, 0.72, 0.5, 1), Vector4(0.6, 0.85, 1, 1), Vector4(1, 0.65, 0.85, 1) }

-- This runs on the server. The colour is a field of the engine's own Model 3D, and those are shared as well.
function Collector:Start()
    if self.Player then self.Object:Get(Model3D).Color = colors[(self.Player.Number - 1) % #colors + 1] end
end

return Collector
