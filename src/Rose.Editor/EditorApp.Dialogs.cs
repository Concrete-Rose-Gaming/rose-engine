using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Data;
using Rose.Scenes;
using Rose.Tools;
using SDL3;

namespace Rose.Editor;

/// <summary>The first page, and the windows that ask for something.</summary>
internal sealed unsafe partial class EditorApp
{
    private void DrawWelcome()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.WorkPos + viewport.WorkSize * 0.5f, ImGuiCond.Always, new Vector2(0.5f));
        ImGui.SetNextWindowSize(Vector2.Min(new Vector2(840, 440) * Theme.K, viewport.WorkSize * 0.95f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Theme.Grid(8)));
        if (ImGui.Begin("Welcome", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoTitleBar))
        {
            var left = Theme.Grid(64);
            if (ImGui.BeginChild("begin", new Vector2(left, 0)))
            {
                Ui.Heading("Rose Editor", Theme.Title);
                Ui.Text($"Version {EngineVersion.Text}", Theme.Muted);
                ImGui.Dummy(new Vector2(1, Theme.Grid(4)));
                var size = new Vector2(-1, Theme.Grid(11));
                if (Ui.Primary($"{Icon.Plus}  New project", size)) Ask("New project");
                if (ImGui.Button($"{Icon.OpenFolder}  Open project", size)) ChooseFolder(folder => Attempt(() => OpenProject(EditorProject.Open(folder))));
                if (Ui.Ghost($"{Icon.Help}  Learn how", size: size)) ShowHelp();
                if (_message.Length > 0) { ImGui.Spacing(); Ui.Wrapped(_message, Theme.Danger); }
            }
            ImGui.EndChild();
            ImGui.SameLine(0, Theme.Grid(8));
            if (ImGui.BeginChild("recent")) DrawRecent();
            ImGui.EndChild();
        }
        ImGui.End();
        ImGui.PopStyleVar();
    }

    /// <summary>The projects opened lately, the last one first.</summary>
    private void DrawRecent()
    {
        ImGui.Dummy(new Vector2(1, Theme.Grid(1)));
        Ui.Heading("Recent projects", Theme.Body);
        ImGui.Spacing();
        if (_settings.Recent.Count == 0) Ui.Nothing(Icon.Folder, "None yet", "What you open comes here. You can also drop a project's folder on this window.");
        foreach (var folder in _settings.Recent.ToList())
        {
            var there = Directory.Exists(folder);
            var at = ImGui.GetCursorScreenPos();
            var line = ImGui.GetTextLineHeight();
            var size = new Vector2(ImGui.GetContentRegionAvail().X, line * 2 + Theme.Grid(4));
            ImGui.BeginDisabled(!there);
            if (ImGui.Selectable($"##{folder}", false, ImGuiSelectableFlags.None, size)) _pending = () => Attempt(() => OpenProject(EditorProject.Open(folder)));
            ImGui.EndDisabled();
            Ui.Tip(there ? folder : $"{folder}\nThis folder is not there any more.");
            var draw = ImGui.GetWindowDrawList();
            var text = at + new Vector2(Theme.Grid(11), Theme.Grid(2));
            draw.AddText(at + new Vector2(Theme.Grid(3), (size.Y - line) * 0.5f), Theme.Color(there ? Theme.Primary : Theme.Faint), Icon.Folder);
            Ui.Clipped(draw, text, size.X - Theme.Grid(13), Path.GetFileName(folder), there ? Theme.Text : Theme.Faint);
            Ui.Clipped(draw, text + new Vector2(0, line), size.X - Theme.Grid(13), Path.GetDirectoryName(folder) ?? "", Theme.Faint);
        }
    }

    private void Ask(string dialog)
    {
        (_dialog, _message, _newName) = (dialog, "", dialog switch { "New project" => "My Game", "New scene" => "level", "New material" => "Material", "New shader" => "Shader", "New tool" => "MyTool", "New plugin" => "My Plugin", _ => "MyScript" });
        if (_newFolder.Length == 0)
        {
            var documents = SDL.GetUserFolder(SDL.Folder.Documents);
            _newFolder = Path.Combine(string.IsNullOrEmpty(documents) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : documents, "Rose Projects");
        }
        _new3D = _scene?.Is3D ?? false;
        // As the last one, or as the project already does it.
        _newLua |= _project is { } project && project.ScriptFiles is { Count: > 0 } all && all.All(f => Path.GetExtension(f) == LuaScripts.Extension);
    }

    /// <summary>Go on with <paramref name="then"/>, after offering to save if anything would be lost.</summary>
    private void AskToSave(Action then)
    {
        CommitInspector();
        if (!UnsavedWork) { then(); return; }
        (_afterSaving, _dialog) = (then, "Save changes?");
    }

    private void ChooseFolder(Action<string> then)
    {
        _onFolder = then;
        // Kept in a field: the system calls it later, and it must still be there.
        _folderCallback = (_, files, _) =>
        {
            if (files == 0) { Log.Error($"The folder dialog did not open: {SDL.GetError()}"); return; }
            var first = System.Runtime.InteropServices.Marshal.ReadIntPtr(files);
            if (first != 0) Volatile.Write(ref _chosenFolder, System.Runtime.InteropServices.Marshal.PtrToStringUTF8(first));
        };
        SDL.ShowOpenFolderDialog(_folderCallback, 0, _context.Window.Handle, null!, false);
    }

    private void Dialogs()
    {
        if (Interlocked.Exchange(ref _chosenFolder, null) is { } folder && _onFolder is { } then) then(folder);
        if (_dialog is not null) { ImGui.OpenPopup(_dialog); _dialog = null; }
        var width = 520 * ImGui.GetStyle().FontScaleDpi;

        if (Modal("New project", width * 1.2f))
        {
            var enter = NameField();
            Ui.Text("Folder", Theme.Muted);
            var browse = $"{Icon.OpenFolder}  Browse";
            ImGui.SetNextItemWidth(-Ui.WidthOf(browse) - ImGui.GetStyle().ItemSpacing.X);
            ImGui.InputText("##folder", ref _newFolder, 512);
            ImGui.SameLine();
            if (ImGui.Button(browse)) ChooseFolder(f => _newFolder = f);
            ImGui.Spacing();
            Ui.Text("Begin with", Theme.Muted);
            for (var i = 0; i < Templates.Length; i++) if (TemplateCard(Templates[i], i == _newTemplate)) _newTemplate = i;
            var target = Path.Combine(_newFolder, EditorProject.SafeName(_newName));
            Ui.Small("Makes " + target, Theme.Muted);
            if (Buttons("Create", _newName.Trim().Length > 0 && _newFolder.Length > 0, enter))
            {
                var name = _newName.Trim();
                var template = Path.Combine(AppFolder, "Templates", Templates[_newTemplate].Folder);
                EditorProject? made = null;
                if (Attempt(() => made = EditorProject.Create(target, name, template)))
                {
                    ImGui.CloseCurrentPopup();
                    _pending = () => AskToSave(() => Attempt(() => OpenProject(made!)));
                }
            }
            ImGui.EndPopup();
        }
        if (Modal("New scene", width))
        {
            var enter = NameField();
            ImGui.Checkbox("3D", ref _new3D);
            if (Buttons("Create", _newName.Trim().Length > 0, enter))
            {
                var (name, is3D) = (_newName.Trim(), _new3D);
                ImGui.CloseCurrentPopup();
                _pending = () => AskToSave(() => Attempt(() => NewScene(name, is3D)));
            }
            ImGui.EndPopup();
        }
        if (Modal("New script", width))
        {
            var enter = NameField();
            Ui.Text("Language", Theme.Muted);
            if (ImGui.RadioButton("C#", !_newLua)) _newLua = false;
            ImGui.SameLine();
            if (ImGui.RadioButton("Lua", _newLua)) _newLua = true;
            ImGui.SetItemTooltip("Both can do the same, and a project can have scripts in both");
            if (Buttons("Create", _newName.Trim().Length > 0, enter) && Attempt(() => EditScript(_project!.CreateScript(_newName.Trim(), _newLua))))
            {
                ImGui.CloseCurrentPopup();
                StartBuild();
            }
            ImGui.EndPopup();
        }
        if (Modal("New shader", width))
        {
            var enter = NameField();
            if (Buttons("Create", _newName.Trim().Length > 0, enter) && Attempt(() => EditScript(_project!.CreateShader(_newName.Trim()))))
            {
                ImGui.CloseCurrentPopup();
                StartBuild();
            }
            ImGui.EndPopup();
        }
        if (Modal("New material", width))
        {
            var enter = NameField();
            if (Buttons("Create", _newName.Trim().Length > 0, enter) && Attempt(() => _madeData = _project!.CreateMaterial(_newName.Trim())))
            {
                ImGui.CloseCurrentPopup();
                StartBuild();
            }
            ImGui.EndPopup();
        }
        if (Modal("New tool", width))
        {
            var enter = NameField();
            if (Buttons("Create", _newName.Trim().Length > 0, enter) && Attempt(() => EditScript(_project!.CreateTool(_newName.Trim()))))
            {
                ImGui.CloseCurrentPopup();
                _openTools.Add(_newName.Trim());
                StartBuild();
            }
            ImGui.EndPopup();
        }
        if (Modal("New plugin", width))
        {
            var enter = NameField();
            ImGui.TextWrapped("Makes a folder for it in this project. Copy that folder to give the plugin to others.");
            if (Buttons("Create", _newName.Trim().Length > 0, enter) && Attempt(() => _project!.CreatePlugin(_newName.Trim())))
            {
                ImGui.CloseCurrentPopup();
                ChangePlugins(() => SDL.OpenURL(new Uri(_project!.Plugins.First(p => p.Name == _newName.Trim()).Folder).AbsoluteUri));
            }
            ImGui.EndPopup();
        }
        DrawOffered(width);
        DrawFound(width);
        if (Modal("Save changes?", width))
        {
            Ui.Wrapped("There are changes that are not saved. Without saving, they are lost.", Theme.Text);
            ImGui.Spacing();
            ToTheRight("Save", "Don't save", "Cancel");
            if (Ui.Ghost("Cancel")) { _afterSaving = null; ImGui.CloseCurrentPopup(); }
            ImGui.SameLine();
            if (Ui.Danger("Don't save"))
            {
                // Said clearly, so nothing asks again on the way.
                _history.MarkSaved();
                foreach (var d in Code.Documents) d.Forget();
                _unsavedData.Clear();
                Finish();
            }
            ImGui.SameLine();
            if (Ui.Primary("Save") && SaveAll()) Finish();
            ImGui.EndPopup();

            void Finish()
            {
                (_pending, _afterSaving) = (_afterSaving, null);
                ImGui.CloseCurrentPopup();
            }
        }
        if (_showProject && _project is not null) DrawProjectSettings();
        // Outside every window and popup: this may replace the whole project.
        if (_pending is { } action) { _pending = null; action(); }
    }

    private Action? _pending;

    private void DrawProjectSettings()
    {
        var info = _project!.Info;
        // As high as the list of controls needs, while the screen allows it.
        ImGui.SetNextWindowSizeConstraints(default, ImGui.GetMainViewport().Size * 0.95f);
        ImGui.SetNextWindowSize(new Vector2(560, 0) * ImGui.GetStyle().FontScaleDpi);
        ImGui.SetNextWindowPos(ScreenCenter, ImGuiCond.Appearing, new Vector2(0.5f));
        if (ImGui.Begin("Project settings", ref _showProject, ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize))
        {
            var name = info.Name;
            FormRow.Label("Game name");
            if (ImGui.InputText("##name", ref name, 64)) info.Name = name;
            var changed = ImGui.IsItemDeactivatedAfterEdit();
            FormRow.Label("First scene");
            if (ImGui.BeginCombo("##first", info.StartScene))
            {
                foreach (var s in _project.SceneNames)
                    if (ImGui.Selectable(s, s == info.StartScene)) (info.StartScene, changed) = (s, true);
                ImGui.EndCombo();
            }
            var size = stackalloc int[2] { info.Width, info.Height };
            FormRow.Label("Window size");
            if (ImGui.InputInt2("##size", size)) (info.Width, info.Height) = (Math.Clamp(size[0], 160, 7680), Math.Clamp(size[1], 90, 4320));
            changed |= ImGui.IsItemDeactivatedAfterEdit();
            var support = info.Support;
            FormRow.Label("Problems go to");
            if (ImGui.InputTextWithHint("##support", "you@example.com", ref support, 200)) info.Support = support.Trim();
            changed |= ImGui.IsItemDeactivatedAfterEdit();
            ImGui.SetItemTooltip("Where players can send the report if the game crashes: a mail address or a web page. The game shows it, and sends nothing by itself.");
            changed |= DrawOnline(info);
            changed |= DrawControls(info);
            if (changed) Attempt(() => info.Save(_project.FilePath));
        }
        ImGui.End();
        if (!_showProject) StopAsking();
    }

    private bool DrawOnline(GameProject info)
    {
        ImGui.SeparatorText("Online");
        var changed = false;
        const string Same = "The same as the first scene";
        FormRow.Label("Server's scene");
        if (ImGui.BeginCombo("##online", info.OnlineScene.Length > 0 ? info.OnlineScene : Same))
        {
            foreach (var s in _project!.SceneNames.Prepend(""))
                if (ImGui.Selectable(s.Length > 0 ? s : Same, s == info.OnlineScene)) (info.OnlineScene, changed) = (s, true);
            ImGui.EndCombo();
        }
        ImGui.SetItemTooltip("Where players come to when they go online: it needs a Player Start. The first scene can be a title then, with a button.");
        var room = info.RoomSize;
        FormRow.Label("Players in a room");
        if (ImGui.DragInt("##room", ref room, 0.2f, 0, 100, room > 0 ? "%d" : "no rooms, one world for all")) info.RoomSize = Math.Clamp(room, 0, 100);
        ImGui.SetItemTooltip("For a game that a few play together: each room is a game of its own. Buttons make a room, or join one by its code.");
        changed |= ImGui.IsItemDeactivatedAfterEdit();
        var sight = info.Sight;
        FormRow.Label("Players see");
        if (ImGui.DragFloat("##sight", ref sight, 1, 0, 1e6f, sight > 0 ? "%.0f far" : "everything")) info.Sight = MathF.Max(0, sight);
        ImGui.SetItemTooltip("How far from their character players get to know of things. For big scenes: make it reach a little past the edges of the screen.");
        changed |= ImGui.IsItemDeactivatedAfterEdit();
        var server = info.Server;
        FormRow.Label("Server");
        if (ImGui.InputTextWithHint("##server", "name:7777#code", ref server, 128)) info.Server = server.Trim();
        ImGui.SetItemTooltip("The address that the server says when it starts. File > Export server makes one.\nWhile you play in the editor, a server on this computer is used instead.");
        changed |= ImGui.IsItemDeactivatedAfterEdit();
        if (info.Server.Length > 0 && !Net.ServerAddress.TryParse(info.Server, out _)) ImGui.TextWrapped("That is not a whole address. It looks like play.example.com:7777# and then a code of 26 letters and digits.");
        return changed;
    }

    /// <summary>The control that waits for a key to be pressed.</summary>
    private string? _asksKey;
    private string _newControl = "";

    private void StopAsking()
    {
        if (_asksKey is null) return;
        _asksKey = null;
        _context.Input.StopCatching();
    }

    /// <summary>What the player can do, and with which keys. Returns whether something changed.</summary>
    private bool DrawControls(GameProject info)
    {
        ImGui.SeparatorText("Controls");
        ImGui.TextWrapped("A script asks for one by its name: Input.Button(\"Jump\").IsDown. Player Control uses the first five.");
        var changed = false;
        if (_asksKey is not null && _context.Input.TakeCaught() is { } key)
        {
            var at = info.Controls.FindIndex(c => c.Name == _asksKey);
            if (key != Key.Escape && at >= 0 && !info.Controls[at].Keys.Contains(key)) Set(at, [.. info.Controls[at].Keys, key]);
            StopAsking();
        }
        ImGui.BeginDisabled(_playing is not null);
        var remove = -1;
        if (ImGui.BeginTable("controls", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("name");
            ImGui.TableSetupColumn("keys", ImGuiTableColumnFlags.WidthStretch);
            for (var i = 0; i < info.Controls.Count; i++)
            {
                var (name, keys) = info.Controls[i];
                ImGui.PushID(name);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(name);
                ImGui.TableNextColumn();
                for (var k = 0; k < keys.Count; k++)
                {
                    ImGui.PushID(k);
                    // A gamepad has an A too.
                    var called = (keys[k].Pad is >= PadButton.South and <= PadButton.North ? "Gamepad " : "") + _context.Input.NameOf(keys[k]);
                    if (InLine(called, k == 0)) Set(i, keys.Where((_, n) => n != k).ToList());
                    ImGui.SetItemTooltip("Click to take it off");
                    ImGui.PopID();
                }
                if (_asksKey == name) { if (InLine("Press a key...", keys.Count == 0)) StopAsking(); }
                else if (InLine("+", keys.Count == 0))
                {
                    _asksKey = name;
                    _context.Input.Catch();
                }
                ImGui.SetItemTooltip("Then press a key, a mouse button or something on a gamepad. Escape leaves it as it was.");
                if (Control.BuiltIn.FirstOrDefault(b => b.Name == name) is not { } built)
                {
                    if (InLine("Remove", false)) remove = i;
                }
                else if (!built.Keys.SequenceEqual(keys) && InLine("Reset", false)) Set(i, built.Keys);
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        if (remove >= 0) { info.Controls.RemoveAt(remove); changed = true; }
        var entered = ImGui.InputTextWithHint("##control", "Another, such as Shoot", ref _newControl, 32, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        var free = _newControl.Trim();
        ImGui.BeginDisabled(free.Length == 0 || info.Controls.Any(c => c.Name == free));
        if ((ImGui.Button("Add") || entered) && free.Length > 0 && info.Controls.All(c => c.Name != free))
        {
            info.Controls.Add(new Control(free, []));
            (_newControl, changed) = ("", true);
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        if (changed) _host.Controls.Define(info.Controls);
        return changed;

        void Set(int at, IReadOnlyList<InputBinding> keys)
        {
            info.Controls[at] = info.Controls[at] with { Keys = keys };
            changed = true;
        }

        // Next to the last one while there is room.
        static bool InLine(string text, bool first)
        {
            var style = ImGui.GetStyle();
            var width = ImGui.CalcTextSize(text).X + style.FramePadding.X * 2;
            if (!first)
            {
                ImGui.SameLine();
                if (ImGui.GetContentRegionAvail().X < width) ImGui.NewLine();
            }
            return ImGui.Button(text);
        }
    }

    private static Vector2 ScreenCenter => ImGui.GetMainViewport().Pos + ImGui.GetMainViewport().Size * 0.5f;

    private static bool Modal(string title, float width)
    {
        ImGui.SetNextWindowPos(ScreenCenter, ImGuiCond.Appearing, new Vector2(0.5f));
        ImGui.SetNextWindowSize(new Vector2(width, 0));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Theme.Grid(5)));
        ImGui.PushFont(Theme.Bold, 0);
        var open = ImGui.BeginPopupModal(title, ImGuiWindowFlags.NoResize);
        ImGui.PopFont();
        ImGui.PopStyleVar();
        return open;
    }

    /// <summary>The name asked for by a dialog, ready to type over. Returns whether Enter was pressed in it.</summary>
    private bool NameField()
    {
        Ui.Text("Name", Theme.Muted);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(-1);
        Ui.BeginWrong(_message.Length > 0 || _newName.Trim().Length == 0);
        var enter = ImGui.InputText("##name", ref _newName, 64, ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
        if (ImGui.IsItemEdited()) _message = "";
        Ui.EndWrong();
        if (_newName.Trim().Length == 0) Ui.Small("It needs a name.", Theme.Danger);
        ImGui.Spacing();
        return enter;
    }

    /// <summary>What a project can begin with: a card that is chosen as a whole.</summary>
    private static bool TemplateCard((string Folder, string Title, string About) template, bool on)
    {
        ImGui.PushID(template.Folder);
        var at = ImGui.GetCursorScreenPos();
        var line = ImGui.GetTextLineHeight();
        var pad = Theme.Grid(3);
        var wide = ImGui.GetContentRegionAvail().X;
        var high = ImGui.CalcTextSize(template.About, false, wide - pad * 2).Y;
        var size = new Vector2(wide, high + line + Theme.Grid(1) + pad * 2);
        var clicked = Ui.Area("card", size);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, Theme.Color(on ? Theme.Selected : ImGui.IsItemActive() ? Theme.FieldActive : ImGui.IsItemHovered() ? Theme.FieldHovered : Theme.Field), Theme.Grid(2));
        if (on) draw.AddRect(at, at + size, Theme.Color(Theme.Primary), Theme.Grid(2), 0, 1.5f * Theme.K);
        ImGui.PushFont(Theme.Bold, 0);
        draw.AddText(at + new Vector2(pad), Theme.Color(on ? Theme.PrimaryText : Theme.Text), template.Title);
        ImGui.PopFont();
        if (on) draw.AddText(new(at.X + size.X - pad - line, at.Y + pad), Theme.Color(Theme.PrimaryText), Icon.Check);
        // Drawn over the card, and then back to below it.
        var after = ImGui.GetCursorPos();
        ImGui.SetCursorScreenPos(at + new Vector2(pad, pad + line + Theme.Grid(1)));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wide - pad * 2);
        Ui.Text(template.About, Theme.Muted);
        ImGui.PopTextWrapPos();
        ImGui.SetCursorPos(after);
        ImGui.Dummy(Vector2.Zero);
        ImGui.PopID();
        return clicked;
    }

    /// <summary>Put the next buttons at the right end of the dialog, where the last one is the one to press.</summary>
    private static void ToTheRight(params ReadOnlySpan<string> labels)
    {
        var width = ImGui.GetStyle().ItemSpacing.X * (labels.Length - 1);
        foreach (var label in labels) width += Ui.WidthOf(label);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, ImGui.GetContentRegionAvail().X - width));
    }

    private bool Buttons(string yes, bool allowed, bool enter)
    {
        if (_message.Length > 0) Ui.Wrapped($"{Icon.Error}  {_message}", Theme.Danger);
        ImGui.Spacing();
        ToTheRight("Cancel", yes);
        if (Ui.Ghost("Cancel")) ImGui.CloseCurrentPopup();
        ImGui.SameLine();
        ImGui.BeginDisabled(!allowed);
        var pressed = Ui.Primary(yes) || (enter && allowed);
        ImGui.EndDisabled();
        return pressed;
    }
}
