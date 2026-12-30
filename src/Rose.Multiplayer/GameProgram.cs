using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Rose.Data;
using Rose.Net;
using Rose.Scenes;
using Rose.Server;
using SDL3;

namespace Rose.Multiplayer;

/// <summary>
/// The program that an exported game is: &lt;Name&gt;(.exe), with Game/ beside it that has project.rose, Scenes, Prefabs, Content,
/// Engine and Scripts.dll. An exported server is the same program without Engine, which has what pictures need. It takes the commands
/// of <see cref="ZoneServerCli"/>, and with none it runs, with accounts and backups in folders beside it.
/// <c>--game FOLDER</c> plays another folder, and <c>--helper</c> is for <see cref="Helper"/>.
/// </summary>
public static class GameProgram
{
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        Session? session = null;
        GameProject? project = null;
        try
        {
            var folder = Value(args, "--game") is { } other ? Path.GetFullPath(other) : Path.Combine(AppContext.BaseDirectory, "Game");
            var helper = Value(args, "--helper");
            // Before anything that has something to say.
            var order = helper is null ? null : Helper.Listen();
            project = GameProject.Load(Path.Combine(folder, GameProject.FileName));
            var game = new OnlineGame(folder, project, OnlineGame.MarkOf(LoadScripts(folder)));
            if (!Directory.Exists(Path.Combine(folder, "Engine")))
            {
                // Only while it is a server: not for a key or a backup.
                if (args is [] or ["run", ..]) session = new Session(Path.Combine(AppContext.BaseDirectory, "Logs"), project.Name + " Server");
                return RunServer(args, game, folder);
            }
            if (helper == Helper.Server) return order!.Serve(game, folder);

            var own = helper is null ? Saves.PlayerFolder(project.Name) : Path.Combine(folder, "Players", helper);
            if (own is not null) session = new Session(Path.Combine(own, "Logs"), project.Name);
            Func<SceneHost, IDisposable?> connect = host => order is not null ? order.Join(game, host)
                : ServerAddress.TryParse(project.Server, out var address) ? OnlineConnection.WithAccounts(game, host, address, own is null ? null : Path.Combine(own, "server.json")) : null;
            return Engine.Run(new SceneGame(folder, project, connect) { OwnFolder = own }, EngineOptions.Parse(args, new EngineOptions
            {
                Title = helper is null ? project.Name : $"{project.Name}: {helper}", Width = project.Width, Height = project.Height, ContentDirectory = Path.Combine(folder, "Engine"),
            }));
        }
        catch (Exception ex)
        {
            var report = session?.Report(ex);
            Log.Error(ex.ToString());
            // There is no console on Windows: say it where the player can see it, unless a test is driving.
            if (args.Length == 0) SDL.ShowSimpleMessageBox(SDL.MessageBoxFlags.Error, $"{project?.Name ?? "The game"} had to stop", ex.Message
                + (report is null ? "" : $"\n\nA report of what happened is in\n{report}{(project is { Support.Length: > 0 } ? $"\nPlease send it to {project.Support}" : "")}"), 0);
            return 1;
        }
        finally { session?.Dispose(); }
    }

    private static int RunServer(string[] args, OnlineGame game, string folder)
    {
        if (args.Length == 0)
        {
            string Beside(string name) => Path.Combine(AppContext.BaseDirectory, name);
            var key = Beside("server.key");
            if (!File.Exists(key)) ConnectTokenAuthority.WriteKeyFile(key, ConnectTokenAuthority.NewSecretKey());
            args = ["run", "--key", key, "--accounts", Beside("Players"), "--backups", Beside("Backups")];
            if (game.RoomSize > 0) args = [.. args, "--rooms", $"{OnlineGame.MostRooms}", "--room-size", $"{game.RoomSize}"];
        }
        return ZoneServerCli.Run(args, "Server", game.ProtocolId, OnlineGame.TickRate, options => game.CreateServer(options, new DataStore(Path.Combine(folder, "Content"))),
            (options, lobby) => game.CreateLobby(options, lobby, new DataStore(Path.Combine(folder, "Content"))));
    }

    private static string? Value(string[] args, string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;

    private static Assembly? LoadScripts(string folder)
    {
        var file = Path.Combine(folder, "Scripts.dll");
        if (!File.Exists(file)) return null;
        // From memory: the editor replaces the file while a window that it opened may still be closing.
        var assembly = AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(File.ReadAllBytes(file)));
        // Runs the code the generator wrote to register each script by name.
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }
}
