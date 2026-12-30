-- Keeps coins on the island. It runs on the server, and the coins that it makes appear for all players.
local CoinMaker = Script {
    Coins = Whole(5, { Tip = "How many there are at a time.", Min = 1, Max = 50 }),
    Wait = Field(2, { Tip = "Seconds until there is a new one." }),
    Sound = Asset("Sound", { Tip = "Heard by everybody when one is collected." }),
}

-- Each object that hangs on this one is a place for a coin.
function CoinMaker:Start()
    self.time = 0
    for i = 1, self.Coins do self:Make() end
end

function CoinMaker:FixedUpdate(seconds)
    if #self.Scene:All(Coin) >= self.Coins then return end
    self.time = self.time + seconds
    if self.time < self.Wait then return end
    self.time = 0
    self:Make()
end

function CoinMaker:Make()
    local free = {}
    for _, spot in ipairs(self.Object.Children) do
        local taken = false
        for _, coin in ipairs(self.Scene:All(Coin)) do
            taken = taken or Vector3.Distance(coin.Object.WorldPosition, spot.WorldPosition) < 0.5
        end
        if not taken then table.insert(free, spot) end
    end
    if #free > 0 then self.Scene:Spawn("Coin", free[math.random(#free)].WorldPosition) end
end

-- A server has no speakers: it tells the players, and what they hear happens in OnTold.
function CoinMaker:Collected()
    self:TellEveryone("collected")
end

function CoinMaker:OnTold(message)
    self.Audio:Play(self.Sound)
end

return CoinMaker
