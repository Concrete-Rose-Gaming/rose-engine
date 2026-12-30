-- Writes how many coins are collected into the Screen Text on the same object.
local CoinCounter = Script {}

function CoinCounter:Start()
    self.all = #self.Scene:All(Coin)
end

function CoinCounter:Update(seconds)
    local left = #self.Scene:All(Coin)
    local text = self.Object:Get(ScreenText)
    if left == 0 then
        text.Text = "Go to the end!"
    else
        text.Text = "Coins " .. self.all - left .. " / " .. self.all
    end
end

return CoinCounter
