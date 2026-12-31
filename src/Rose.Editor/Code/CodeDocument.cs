namespace Rose.Editor;

/// <summary>A file of code that is open: its text as it is now, and whether that is on the disk too.</summary>
internal sealed class CodeDocument
{
    /// <summary>What is on the disk, as far as is known here.</summary>
    private string _saved = "";
    private DateTime _readAt;

    public string Path { get; }
    public CodeLanguage Language { get; }
    public string Text { get; private set; }
    public bool Unsaved { get; private set; }
    /// <summary>Counts how often the text came from the disk, so that who shows it knows when to show it anew.</summary>
    public int Reads { get; private set; }

    public CodeDocument(string path)
    {
        (Path, Language) = (path, CodeLanguage.Of(path));
        Text = _saved = File.ReadAllText(path);
        _readAt = File.GetLastWriteTimeUtc(path);
    }

    /// <summary>Taking a change back until the text is as it was saved leaves nothing to save.</summary>
    public void Change(string text) => (Text, Unsaved) = (text, text != _saved);

    public void Save()
    {
        // Through a second file, so a full disk or a crash never leaves half a script.
        var temporary = Path + ".tmp";
        File.WriteAllText(temporary, Text);
        File.Move(temporary, Path, overwrite: true);
        _readAt = File.GetLastWriteTimeUtc(Path);
        (_saved, Unsaved) = (Text, false);
    }

    /// <summary>What was changed here is not wanted: back to the text as it was saved.</summary>
    public void Discard()
    {
        if (!Unsaved) return;
        (Text, Unsaved) = (_saved, false);
        Reads++;
    }

    /// <summary>Changed by another program, and not here: take that version.</summary>
    public void Refresh()
    {
        if (Unsaved || !File.Exists(Path) || File.GetLastWriteTimeUtc(Path) == _readAt) return;
        Text = _saved = File.ReadAllText(Path);
        _readAt = File.GetLastWriteTimeUtc(Path);
        Reads++;
    }
}
