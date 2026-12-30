-- Something to collect. On a server it is there once for everybody, so only the first to touch it gets it.
local Coin = Script {}

function Coin:OnTouch(other)
    local collector = other:Get(Collector)
    if not collector then return end
    collector.Coins = collector.Coins + 1
    self.Object:Destroy()
    self.Scene:Find("Coins"):Get(CoinMaker):Collected()
end

return Coin
