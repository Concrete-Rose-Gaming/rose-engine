namespace Rose.Scenes;

public enum ConnectionState
{
    /// <summary>The game runs here alone.</summary>
    Offline,
    /// <summary>On the way to the server. The scene goes on until its answer.</summary>
    Connecting,
    /// <summary>Everybody plays in the server's scene.</summary>
    Online,
}

/// <summary>The way from a game to its server. The program that plays the game gives one to the <see cref="SceneHost"/>.</summary>
internal interface IConnection
{
    ConnectionState State { get; }
    /// <summary>Why it did not work, or ended, as a sentence for the player. Empty when nothing went wrong.</summary>
    string Problem { get; }
    /// <summary>What the player was called here the last time, or empty.</summary>
    string LastName { get; }
    /// <param name="name">What others call the player, or empty.</param>
    /// <param name="password">To come back from another computer, or empty.</param>
    void Join(string name, string password);
    void Leave();

    // The game's own steps go through it, because online the server has a say in them.
    void FixedUpdate(ScenePlayer play, float seconds);
    void Update(ScenePlayer play, float seconds);
}
