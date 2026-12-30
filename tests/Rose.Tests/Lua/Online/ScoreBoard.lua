-- Writes who has how many coins. Its object has no Online: every player has a screen of their own.
local ScoreBoard = Script {}

function ScoreBoard:Update(seconds)
    local all = {}
    for _, p in ipairs(self.Scene.Players) do
        local collector = p.Object and p.Object:Get(Collector)
        table.insert(all, { Name = p.IsMe and "You" or p.Name, Coins = collector and collector.Coins or 0 })
    end
    table.sort(all, function(a, b) return a.Coins > b.Coins end)
    local lines = {}
    for i, p in ipairs(all) do lines[i] = p.Name .. ": " .. p.Coins end
    self.Object:Get(ScreenText).Text = table.concat(lines, "\n")
end

return ScoreBoard
