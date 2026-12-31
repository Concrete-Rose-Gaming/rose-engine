namespace Rose.Editor;

/// <summary>Looks for a text in a document, and goes from one place where it stands to the next.</summary>
internal sealed class CodeSearch
{
    private string _in = "", _for = "";

    public string Wanted = "";
    /// <summary>Where each one begins.</summary>
    public IReadOnlyList<int> Places { get; private set; } = [];
    /// <summary>Which of them is looked at.</summary>
    public int Current { get; private set; }
    public int? At => Current < Places.Count ? Places[Current] : null;

    /// <summary>Look again if the text or the wanted words are others than before. Returns whether they were.</summary>
    public bool Look(string text)
    {
        if (ReferenceEquals(text, _in) && Wanted == _for) return false;
        var near = At ?? 0;
        (_in, _for) = (text, Wanted);
        var places = new List<int>();
        if (Wanted.Length > 0)
            for (var at = 0; (at = text.IndexOf(Wanted, at, StringComparison.OrdinalIgnoreCase)) >= 0; at += Wanted.Length) places.Add(at);
        Places = places;
        // Go on from where it was, and not from the top at each letter.
        Current = Math.Max(0, places.FindIndex(p => p >= near));
        return true;
    }

    public void Go(int by)
    {
        if (Places.Count > 0) Current = ((Current + by) % Places.Count + Places.Count) % Places.Count;
    }
}
