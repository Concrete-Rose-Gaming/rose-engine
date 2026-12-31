using Rose.Formats;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>Makes programs of a project: the finished game, its server, and what others read while it is tried out.</summary>
internal sealed class GameExporter(EditorProject project)
{
    internal static string PlayerProgram(string folder) =>
        (Directory.Exists(folder) ? Directory.EnumerateFiles(folder).FirstOrDefault(f => Path.GetFileName(f) is "RosePlayer" or "RosePlayer.exe") : null)
        ?? throw new FileNotFoundException($"The player program is missing from {folder}. Unzip the whole Rose Engine download again.");

    /// <summary>
    /// Make a folder that is the finished game: the player program under the game's name, and everything it needs.
    /// It runs on the kind of system this editor runs on. Returns the program's path.
    /// </summary>
    public string Export(string outputFolder, string playerFolder, string engineContent) => Export(outputFolder, playerFolder, engineContent, EditorProject.SafeName(project.Info.Name));

    /// <summary>Make a folder that is the game's server. Exported over an earlier one, it keeps the server's key, players and backups.</summary>
    /// <param name="playerFolder">Has the player program for the system that the server is to run on.</param>
    public string ExportServer(string outputFolder, string playerFolder)
    {
        var program = Export(outputFolder, playerFolder, null, EditorProject.SafeName(project.Info.Name) + " Server");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(program)!, "Read me.txt"), $"""
            This is the server of {project.Info.Name}. Start {Path.GetFileName(program)} and leave it running.{(Path.GetExtension(program).Length > 0 ? "" : """

            It has no window: open a terminal in this folder and type ./Server
            If it says "Permission denied", type chmod +x Server first.
            """)}

            The first time, it says its address, with a # and a code in it. Put that into Project > Settings of the game in Rose Editor, with
            the name or number of this computer on the internet in place of <this server>, and export the game again.
            Players come in through port 7777, on both TCP and UDP: open it in the firewall and the router.

            server.key and Players belong to you alone. Without them nobody can come back, so keep the copies in Backups somewhere else too.
            {Path.GetFileName(program)} help lists what else it can do.

            """.ReplaceLineEndings());
        return program;
    }

    private string Export(string outputFolder, string playerFolder, string? engineContent, string name)
    {
        var player = PlayerProgram(playerFolder);
        var build = project.Build();
        if (!build.Succeeded) throw new InvalidDataException("Fix these first: " + string.Join("; ", build.ContentErrors.Concat(build.ScriptProblems.Select(p => p.ToString()))));
        GameProject.ScenePath(project.Scenes, project.Info.StartScene); // throws when it is not there

        var target = Path.Combine(Path.GetFullPath(outputFolder), name);
        var game = Path.Combine(target, "Game");
        var part = game + ".part";
        // Replace an earlier export, but never a folder that is something else.
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any() && !new[] { game, part }.Any(f => File.Exists(Path.Combine(f, GameProject.FileName))))
            throw new IOException($"{target} has other files in it. Choose another folder.");
        var program = Path.Combine(target, (engineContent is null ? "Server" : name) + Path.GetExtension(player));
        // Without an ending, as on Linux, the program of a game called Game would have the name of the folder beside it.
        if (program.Equals(game, StringComparison.OrdinalIgnoreCase)) program = Path.Combine(target, "Play " + name);
        // The game is made beside the old one, which stays until all else is done: the old program may be running, and can't be replaced then.
        if (Directory.Exists(part)) Directory.Delete(part, recursive: true);
        WriteGame(part, build.Scripts, engineContent);
        File.Copy(player, program, overwrite: true);
        if (engineContent is null) MakeConsoleProgram(program);
        else foreach (var file in Directory.EnumerateFiles(playerFolder).Where(f => f != player)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        if (Directory.Exists(game)) Directory.Delete(game, recursive: true);
        Directory.Move(part, game);
        return program;
    }

    /// <summary>
    /// The game as it is on the screen now, for the other programs that try it out: a server, and other players.
    /// Returns the folder. What did not change since the last time is still there, so it takes a moment only once.
    /// </summary>
    /// <param name="scene">The open scene, with changes that may not be saved yet.</param>
    /// <param name="serverScene">What the server begins in.</param>
    public string WriteTrial(byte[]? scripts, string engineContent, (string Name, string Text)? scene, string serverScene)
    {
        var game = Directory.CreateDirectory(project.TrialFolder).FullName;
        foreach (var part in new[] { "Scenes", "Prefabs" })
            if (Directory.Exists(Path.Combine(game, part))) Directory.Delete(Path.Combine(game, part), recursive: true);
        File.Delete(Path.Combine(game, "Scripts.dll"));
        WriteGame(game, scripts, engineContent);
        if (scene is { } open) File.WriteAllText(Path.Combine(game, "Scenes", open.Name + SceneFile.Extension), open.Text);
        var file = Path.Combine(game, GameProject.FileName);
        var info = GameProject.Load(file);
        info.OnlineScene = serverScene;
        info.Save(file);
        return game;
    }

    /// <summary>A program for Windows says in its header whether it has a console. The player's says no, and a server has something to say.</summary>
    internal static void MakeConsoleProgram(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        using var reader = new BinaryReader(file);
        if (file.Length < 0x40 || reader.ReadUInt16() != 0x5A4D) return; // MZ: not for Windows
        file.Position = 0x3C;
        var header = reader.ReadInt32();
        file.Position = header;
        if (reader.ReadUInt32() != 0x4550) throw new InvalidDataException($"{path} is damaged"); // PE
        file.Position = header + 24 + 68;
        file.WriteByte(3); // from 2, a program with windows
    }

    /// <param name="engineContent">Null for a server, which draws nothing.</param>
    private void WriteGame(string game, byte[]? scripts, string? engineContent)
    {
        Directory.CreateDirectory(game);
        project.Info.Save(Path.Combine(game, GameProject.FileName));
        EditorProject.CopyFolder(project.Scenes, Path.Combine(game, "Scenes"), f => f.EndsWith(SceneFile.Extension, StringComparison.OrdinalIgnoreCase));
        // A game has one folder of them. The project's own come last, over those of plugins with the same name.
        foreach (var folder in project.PrefabFolders.Reverse()) EditorProject.CopyFolder(folder, Path.Combine(game, "Prefabs"), f => f.EndsWith(Rose.Scenes.Prefabs.Extension, StringComparison.OrdinalIgnoreCase));
        EditorProject.CopyFolder(project.Built, Path.Combine(game, "Content"), IsContent);
        if (engineContent is not null) EditorProject.CopyFolder(engineContent, Path.Combine(game, "Engine"), IsContent, recurse: false);
        if (scripts is not null) File.WriteAllBytes(Path.Combine(game, "Scripts.dll"), scripts);

        static bool IsContent(string f) => Path.GetFileName(f) == Manifest.FileName || Path.GetExtension(f).StartsWith(".r", StringComparison.Ordinal);
    }
}
