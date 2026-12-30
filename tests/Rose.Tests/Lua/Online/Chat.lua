-- What players say to each other. It is on the Text Box that they type in; the text that hangs on it has what was said.
local Chat = Script {
    Lines = Whole(6, { Tip = "How many lines stay." }),
}

-- Each player's own screen: the server types nothing.
Chat.RunsOn = RunsOn.Players

function Chat:Update(seconds)
    if self.Input:Button("Chat"):TakePress() then self.Object:Get(TextBox):StartTyping() end
end

-- With the player who pressed Enter. What they typed goes to the server.
function Chat:OnEnter(text)
    self.Object:Get(TextBox).Text = ""
    text = text:match("^%s*(.-)%s*$")
    if text ~= "" then self:TellServer(text) end
end

-- On the server. It shares the text with all players. Somebody may send more than the box lets them type, so it cuts that off.
function Chat:OnAsked(player, message)
    self.said = self.said or {}
    table.insert(self.said, player.Name .. ": " .. message:sub(1, 100))
    if #self.said > self.Lines then table.remove(self.said, 1) end
    self.Object.Children[1]:Get(ScreenText).Text = table.concat(self.said, "\n")
end

return Chat
