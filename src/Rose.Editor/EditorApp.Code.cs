namespace Rose.Editor;

/// <summary>Writing code, in place of the scene: what the code workspace needs from the project.</summary>
internal sealed partial class EditorApp
{
    /// <summary>The code is in the window, and not the scene.</summary>
    private bool _showCode;
    /// <summary>Playing began from the code, so stopping goes back to it.</summary>
    private bool _backToCode;
    private CodeWorkspace? _codeWorkspace;
    private CodeWorkspace Code => _codeWorkspace ??= new CodeWorkspace(new CodeDoor(this), DrawConsole);

    private IEnumerable<ScriptProblem> AllProblems => _problems.Concat(_shaderProblems).Concat(_toolProblems);

    private void ShowCode(bool code)
    {
        if (_scene is null || code == _showCode) return;
        CommitInspector();
        if (code && _history.IsOpen) return; // something is being dragged in the scene
        _showCode = code;
        if (code) return;
        // All panels come back at once, and the last of them would be in front.
        (Code.Whole, _frontContent) = (false, 2);
    }

    /// <summary>Open a script, at a line if there is one to go to.</summary>
    private void EditScript(string path, int line = 0)
    {
        ShowCode(true);
        Code.Open(path, line);
    }

    /// <summary>While the game is played the scene can't be saved, but scripts can.</summary>
    private void SaveCode()
    {
        if (_playing is null) SaveAll();
        else if (Attempt(SaveScripts)) _toasts.Done("Saved");
    }

    private void SaveScripts() => Works.OfType<CodeWork>().Single().Save();

    /// <summary>For a message that only has the name of a file.</summary>
    private void EditNamed(string file, int line)
    {
        if (FileNamed(file) is { } path) EditScript(path, line);
    }

    private string? FileNamed(string file) => _project?.ScriptFiles.Concat(_project.ToolFiles).FirstOrDefault(f => Path.GetFileName(f) == file);

    private void DrawConsole() => _console.Draw(file => FileNamed(file) is not null);

    private void OpenInCodeEditor(string? script = null)
    {
        if (_project!.OpenInCodeEditor(script)) return;
        Log.Warn("Found neither Visual Studio Code nor Visual Studio. Help > Contents > Scripts says how to get one.");
        if (script is not null) SDL3.SDL.OpenURL(new Uri(script).AbsoluteUri);
    }

    /// <summary>The project as the code workspace sees it.</summary>
    private sealed class CodeDoor(EditorApp app) : ICodeProject
    {
        public IReadOnlyList<CodeGroup> Groups =>
        [
            new("Scripts", Icon.Script, "New script", app._project!.ScriptFiles),
            new("Tools", Icon.Tool, "New tool", app._project.ToolFiles),
            new("Shaders", Icon.Shader, "New shader", app._project.ShaderFiles),
        ];

        public IEnumerable<ScriptProblem> Problems => app.AllProblems;
        public bool Attempt(Action action) => app.Attempt(action);
        public void New(string dialog) => app.Ask(dialog);

        public void OpenOutside(string path)
        {
            if (Path.GetExtension(path) is ".cs" or LuaScripts.Extension) app.OpenInCodeEditor(path);
            else SDL3.SDL.OpenURL(new Uri(path).AbsoluteUri);
        }
    }
}
