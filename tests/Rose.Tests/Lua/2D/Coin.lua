-- Something to collect. It goes away when the player touches it.
local Coin = Script {
    Sound = Asset("Sound", { Tip = "Heard when it is collected." }),
}

-- Any object with a Player Control counts as the player.
function Coin:OnTouch(other)
    if not other:Get(PlayerControl) then return end
    self.Audio:Play(self.Sound)
    self.Object:Destroy()
    print(#self.Scene:All(Coin) .. " coins left")
end

return Coin
