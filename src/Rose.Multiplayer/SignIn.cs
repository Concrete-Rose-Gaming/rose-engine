using System.Security.Cryptography;
using System.Text.Json;
using Rose.Net;

namespace Rose.Multiplayer;

/// <summary>
/// The way to a server with accounts. Players need not know that they have one: the first time it is made for them, and what signs
/// them in again is kept on their computer, for each name that was used there.
/// </summary>
/// <param name="memory">The file to keep it in, or null to forget it.</param>
internal sealed class SignIn(OnlineGame game, ServerAddress address, string? memory)
{
    // Server code: name: session. The last name used comes last.
    private readonly Dictionary<string, List<(string Name, string Session)>> _known = Read(memory);

    private List<(string Name, string Session)> Known
    {
        get
        {
            if (!_known.TryGetValue(address.Code, out var list)) _known[address.Code] = list = [];
            return list;
        }
    }

    public string LastName => Known is [.., var last] ? last.Name : "";

    public async Task<Way> Ask(string name, string password)
    {
        var client = new LoginClient(address, game.ProtocolId);
        LoginAnswer answer;
        if (password.Length > 0)
        {
            answer = await client.SignInAsync(name, password).ConfigureAwait(false);
            if (answer.Result == LoginResult.WrongNameOrPassword && await client.CreateAccountAsync(name, password).ConfigureAwait(false) is { Result: not LoginResult.NameTaken } made) answer = made;
        }
        else
        {
            var before = name.Length == 0 ? Known.LastOrDefault() : Known.Find(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase));
            answer = before.Session is { } session ? await client.ResumeAsync(session).ConfigureAwait(false) : new LoginAnswer(LoginResult.SessionEnded);
            if (answer.Result == LoginResult.SessionEnded)
            {
                var called = name.Length > 0 ? name : $"Guest-{Random.Shared.Next(100000, 1000000)}";
                answer = await client.CreateAccountAsync(called, Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))).ConfigureAwait(false);
            }
        }
        if (!answer.Ok || answer.Token is null) return new Way("", 0, null, answer.Text);
        if (answer is { Session: { } next, Name: { } known })
        {
            Known.RemoveAll(k => string.Equals(k.Name, known, StringComparison.OrdinalIgnoreCase));
            Known.Add((known, next));
            Write();
        }
        return new Way(address.Host, address.Port, answer.Token);
    }

    private static Dictionary<string, List<(string, string)>> Read(string? memory)
    {
        var known = new Dictionary<string, List<(string, string)>>(StringComparer.Ordinal);
        if (memory is null || !File.Exists(memory)) return known;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(memory));
            foreach (var server in doc.RootElement.EnumerateObject())
                known[server.Name] = server.Value.EnumerateObject().Select(p => (p.Name, p.Value.GetString() ?? "")).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { known.Clear(); }
        return known;
    }

    private void Write()
    {
        if (memory is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(memory)!);
            using (var file = new FileStream(memory + ".new", FileMode.Create))
            using (var w = new Utf8JsonWriter(file, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                foreach (var (code, players) in _known)
                {
                    w.WriteStartObject(code);
                    foreach (var (name, session) in players) w.WriteString(name, session);
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(memory + ".new", UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(memory + ".new", memory, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"The next time the player is a new one, because this cannot be kept: {ex.Message}"); }
    }
}
