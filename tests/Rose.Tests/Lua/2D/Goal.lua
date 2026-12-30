-- The end of the level: opens once every coin is collected.
local Goal = Script {
    NextScene = Field("", { Tip = "The scene to go to. Empty starts this one again." }),
    Sound = Asset("Sound", { Tip = "Heard when the level is finished. It rings on into the next scene." }),
}

function Goal:OnTouch(other)
    if not other:Get(PlayerControl) then return end
    local left = #self.Scene:All(Coin)
    if left > 0 then
        print("Collect the other " .. left .. " coins first")
        return
    end
    self.Audio:Play(self.Sound)
    self.Scene:Load(self.NextScene ~= "" and self.NextScene or self.Scene.Name)
end

return Goal
