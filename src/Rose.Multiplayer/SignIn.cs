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
    /// <summary>
    /// A password that the computer made up is kept beside the remembered sign-ins, as if it were of a server called this and then its
    /// code. Games exported before there were such passwords leave those lines as they are.
    /// </summary>
    private const string PasswordsOf = "passwords of ";

    // Server code: name: session. The last name used comes last.
    private readonly Dictionary<string, List<(string Name, string Text)>> _kept = Read(memory);

    private List<(string Name, string Text)> Sessions => ListOf(address.Code);
    private List<(string Name, string Text)> Passwords => ListOf(PasswordsOf + address.Code);

    private List<(string Name, string Text)> ListOf(string what)
    {
        if (!_kept.TryGetValue(what, out var list)) _kept[what] = list = [];
        return list;
    }

    private static string? Find(List<(string Name, string Text)> among, string name) => among.Find(k => Same(k.Name, name)).Text;
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void Put(List<(string Name, string Text)> among, string name, string text)
    {
        among.RemoveAll(k => Same(k.Name, name));
        among.Add((name, text));
    }

    public string LastName => Sessions is [.., var last] ? last.Name : "";

    public async Task<Way> Ask(string name, string password)
    {
        var client = new LoginClient(address, game.ProtocolId);
        var (answer, madeUp) = password.Length > 0 ? (await WithPassword(client, name, password).ConfigureAwait(false), null)
            : await WithoutPassword(client, name.Length > 0 ? name : LastName).ConfigureAwait(false);
        if (!answer.Ok || answer.Token is null) return new Way("", 0, null, answer.Text);
        if (answer is { Session: { } next, Name: { } known })
        {
            Put(Sessions, known, next);
            if (madeUp is not null) Put(Passwords, known, madeUp);
            Write();
        }
        return new Way(address.Host, address.Port, answer.Token);
    }

    private static async Task<LoginAnswer> WithPassword(LoginClient client, string name, string password)
    {
        var answer = await client.SignInAsync(name, password).ConfigureAwait(false);
        if (answer.Result == LoginResult.WrongNameOrPassword && await client.CreateAccountAsync(name, password).ConfigureAwait(false) is { Result: not LoginResult.NameTaken } made) answer = made;
        return answer;
    }

    /// <summary>
    /// With what is kept of them here, or as somebody new. Whoever was here before never becomes somebody new without a word: they would
    /// have lost everything, and not know why.
    /// </summary>
    /// <returns>And the password that was made up for a new account.</returns>
    private async Task<(LoginAnswer Answer, string? MadeUp)> WithoutPassword(LoginClient client, string name)
    {
        var wasHere = false;
        if (Find(Sessions, name) is { } session)
        {
            var again = await client.ResumeAsync(session).ConfigureAwait(false);
            if (again.Result != LoginResult.SessionEnded) return (again, null);
            wasHere = true;
        }
        if (Find(Passwords, name) is { } kept)
        {
            var again = await client.SignInAsync(name, kept).ConfigureAwait(false);
            if (again.Result != LoginResult.WrongNameOrPassword) return (again, null);
            wasHere = true;
        }
        // If the account is no more, its name is free. If it is there, this takes nothing from it.
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        var made = await client.CreateAccountAsync(name.Length > 0 ? name : $"Guest-{Random.Shared.Next(100000, 1000000)}", password).ConfigureAwait(false);
        return made.Result == LoginResult.NameTaken && wasHere ? (new LoginAnswer(LoginResult.SessionEnded, Reason: name), null) : (made, password);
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
                foreach (var (code, players) in _kept)
                {
                    w.WriteStartObject(code);
                    foreach (var (name, text) in players) w.WriteString(name, text);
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
