using System.Diagnostics;
using System.Text;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>
/// What other programs need to know a project's scripts by: Visual Studio Code and Visual Studio then say what a thing of the engine
/// does when the mouse is over it, and complete names. Rose Editor compiles scripts by itself and never reads any of it.
/// </summary>
internal sealed partial class EditorProject
{
    /// <summary>The engine's assemblies with their descriptions, as the editor brings them: see Rose.Editor.csproj.</summary>
    internal static string ReferenceFolder => Path.Combine(EngineOptions.ShippedContentDirectory("Editor"), "Reference");

    /// <summary>A copy of them in the project, so that its files name no place on this computer. Not something for version control.</summary>
    private string EngineCopy => Path.Combine(Root, ".rose", "Engine");

    /// <summary>The solution at the top of the project, to open in a code editor. Null when there is none yet.</summary>
    public string? Solution => Directory.EnumerateFiles(Root).Where(f => Path.GetExtension(f) is ".sln" or ".slnx").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();

    // Read before .NET's own settings. Everything that a code editor makes goes into .rose, and settings of a folder around the
    // project, which may be somebody's repository, stay out of it.
    private const string Before = """
        <Project>
          <!-- Rose Editor writes this again each time it opens the project. -->
          <PropertyGroup>
            <BaseIntermediateOutputPath>$(MSBuildThisFileDirectory)../Code/$(MSBuildProjectName)/obj/</BaseIntermediateOutputPath>
            <BaseOutputPath>$(MSBuildThisFileDirectory)../Code/$(MSBuildProjectName)/bin/</BaseOutputPath>
            <ImportDirectoryBuildProps>false</ImportDirectoryBuildProps>
            <ImportDirectoryBuildTargets>false</ImportDirectoryBuildTargets>
            <ImportDirectoryPackagesProps>false</ImportDirectoryPackagesProps>
          </PropertyGroup>
        </Project>

        """;

    // What ScriptCompiler does, said in the way of .NET.
    private const string After = """
        <Project>
          <!-- Rose Editor writes this again each time it opens the project. -->
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <LangVersion>LANGUAGE</LangVersion>
            <Nullable>annotations</Nullable>
            <ImplicitUsings>disable</ImplicitUsings>
            <GenerateDocumentationFile>false</GenerateDocumentationFile>
          </PropertyGroup>
          <ItemGroup>
            <Compile Include="$(MSBuildThisFileDirectory)$(MSBuildProjectName).cs" Visible="false" />
            <Compile Include="$(MSBuildProjectDirectory)/../Plugins/*/$(MSBuildProjectName)/**/*.cs" LinkBase="Plugins" />
            <Reference Include="$(MSBuildThisFileDirectory)Rose.Core.dll;$(MSBuildThisFileDirectory)Rose.Engine.dll;$(MSBuildThisFileDirectory)Rose.Scenes.dll;$(MSBuildThisFileDirectory)Rose.Lua.dll;$(MSBuildThisFileDirectory)SDL3-CS.dll" />
            <Analyzer Include="$(MSBuildThisFileDirectory)Rose.Generators.dll" />
          </ItemGroup>
          <!-- What scripts in Lua are to those in C#. -->
          <ItemGroup Condition="'$(MSBuildProjectName)' == 'Scripts'">
            <Compile Include="$(MSBuildThisFileDirectory)Lua/*.cs" Visible="false" />
          </ItemGroup>
          <ItemGroup Condition="'$(MSBuildProjectName)' == 'Tools'">
            <Reference Include="$(MSBuildThisFileDirectory)Rose.Editing.dll;$(MSBuildThisFileDirectory)Hexa.NET.ImGui.dll;$(MSBuildThisFileDirectory)HexaGen.Runtime.dll" />
            <ProjectReference Include="$(MSBuildProjectDirectory)/../Scripts/Scripts.csproj" />
          </ItemGroup>
        </Project>

        """;

    private const string CodeProject = """
        <Project>
          <!-- For Visual Studio Code and Visual Studio, so that they know the engine. Rose Editor compiles the game by itself and does not
               read this. What it brings in is made when Rose Editor opens the project: do that first after getting a copy of it. -->
          <Import Project="../.rose/Engine/Before.props" />
          <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
          <Import Project="../.rose/Engine/After.props" />
          <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" />
        </Project>

        """;

    /// <summary>
    /// Write what is missing. Files that are there already belong to the project's owner and stay as they are, except those in .rose,
    /// which follow the version of the editor. Going without all this is no reason to stop, so problems are only told.
    /// </summary>
    private void WriteCodeProjects()
    {
        if (!Directory.Exists(ReferenceFolder)) return;
        try
        {
            CopyFolder(ReferenceFolder, EngineCopy);
            Put(Path.Combine(EngineCopy, "Before.props"), Before);
            Put(Path.Combine(EngineCopy, "After.props"), After.Replace("LANGUAGE", ScriptCompiler.Language, StringComparison.Ordinal));
            Put(Path.Combine(EngineCopy, "Scripts.cs"), ScriptCompiler.Usings);
            Put(Path.Combine(EngineCopy, "Tools.cs"), ScriptCompiler.Usings + ScriptCompiler.ToolUsings);
            WriteLuaClasses();

            var scripts = Path.Combine(Scripts, "Scripts.csproj");
            var tools = Path.Combine(Tools, "Tools.csproj");
            Directory.CreateDirectory(Scripts);
            if (!File.Exists(scripts)) File.WriteAllText(scripts, CodeProject);
            if (!File.Exists(tools) && ToolFiles.Count > 0)
            {
                Directory.CreateDirectory(Tools);
                File.WriteAllText(tools, CodeProject);
            }
            // The first tool adds a project to a solution that nobody has changed since it was written here.
            var solution = Solution;
            if (solution is null) File.WriteAllText(Path.Combine(Root, SafeName(Info.Name) + ".sln"), SolutionText(File.Exists(tools)));
            else if (File.Exists(tools) && File.ReadAllText(solution) == SolutionText(withTools: false)) File.WriteAllText(solution, SolutionText(withTools: true));
            // Visual Studio Code then offers to install what it needs for C#.
            var advice = Path.Combine(Root, ".vscode", "extensions.json");
            if (!File.Exists(advice))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(advice)!);
                File.WriteAllText(advice, """{ "recommendations": ["ms-dotnettools.csharp"] }""" + "\n");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // On Windows a code editor that is open keeps the files of the engine it has read.
            Log.Warn($"Other code editors may not know this version of the engine yet: {ex.Message} Close them and open the project here again.");
        }

        // Written only when it changes, or a code editor would read everything again after each build.
        static void Put(string path, string text)
        {
            if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text);
        }
    }

    /// <summary>The classes that scripts in Lua become, so that C# which uses them is not underlined. One with a mistake keeps the class it had.</summary>
    private void WriteLuaClasses()
    {
        var folder = Path.Combine(EngineCopy, "Lua");
        var files = ScriptFiles.Where(f => Path.GetExtension(f) == LuaScripts.Extension).ToList();
        if (files.Count == 0 && !Directory.Exists(folder)) return;
        Directory.CreateDirectory(folder);
        foreach (var (file, code) in LuaScripts.Read(files).Classes)
        {
            var path = Path.Combine(folder, Path.GetFileNameWithoutExtension(file) + ".cs");
            if (!File.Exists(path) || File.ReadAllText(path) != code) File.WriteAllText(path, code);
        }
        var names = files.Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.Ordinal);
        foreach (var old in Directory.EnumerateFiles(folder, "*.cs").Where(f => !names.Contains(Path.GetFileNameWithoutExtension(f)))) File.Delete(old);
    }

    private static string SolutionText(bool withTools)
    {
        var projects = new List<(string Name, string Id)> { ("Scripts", "{6D0B7D53-6B0E-4C1C-9C2C-5B1B6E3B7A01}") };
        if (withTools) projects.Add(("Tools", "{6D0B7D53-6B0E-4C1C-9C2C-5B1B6E3B7A02}"));
        var sb = new StringBuilder("\nMicrosoft Visual Studio Solution File, Format Version 12.00\n# Visual Studio Version 17\n");
        foreach (var (name, id) in projects)
            sb.Append($"Project(\"{{9A19103F-16F7-4668-BE54-9A1E7A4F7556}}\") = \"{name}\", \"{name}\\{name}.csproj\", \"{id}\"\nEndProject\n");
        sb.Append("Global\n\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\n\t\tDebug|Any CPU = Debug|Any CPU\n\tEndGlobalSection\n");
        sb.Append("\tGlobalSection(ProjectConfigurationPlatforms) = postSolution\n");
        foreach (var (_, id) in projects) sb.Append($"\t\t{id}.Debug|Any CPU.ActiveCfg = Debug|Any CPU\n\t\t{id}.Debug|Any CPU.Build.0 = Debug|Any CPU\n");
        return sb.Append("\tEndGlobalSection\nEndGlobal\n").Replace("\n", "\r\n").ToString();
    }

    /// <summary>
    /// Open the whole project in Visual Studio Code if it is there, or else its solution in the program that this computer has for it.
    /// A script opened by itself would not know the engine. False when nothing could be started.
    /// </summary>
    /// <param name="script">A script to show at once, or null.</param>
    public bool OpenInCodeEditor(string? script = null)
    {
        if (VisualStudioCode() is { } code)
        {
            var start = new ProcessStartInfo(code) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(Root);
            if (script is not null) start.ArgumentList.Add(script);
            try
            {
                using var _ = Process.Start(start);
                return true;
            }
            catch (System.ComponentModel.Win32Exception ex) { Log.Warn($"Visual Studio Code does not start: {ex.Message}"); }
        }
        return Solution is { } solution && SDL3.SDL.OpenURL(new Uri(solution).AbsoluteUri);
    }

    /// <summary>The program itself on Windows, where the command <c>code</c> is a script that quotes folder names in its own way.</summary>
    private static string? VisualStudioCode()
    {
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        IEnumerable<string> places;
        if (OperatingSystem.IsWindows())
            places = path.Where(p => p.EndsWith("bin", StringComparison.OrdinalIgnoreCase)).Select(p => Path.Combine(p, "..", "Code.exe"))
                .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Microsoft VS Code", "Code.exe"))
                .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft VS Code", "Code.exe"));
        else
            places = path.Append("/usr/local/bin").Append("/opt/homebrew/bin").Append("/snap/bin").Select(p => Path.Combine(p, "code"))
                .Append("/Applications/Visual Studio Code.app/Contents/Resources/app/bin/code");
        return places.FirstOrDefault(File.Exists) is { } found ? Path.GetFullPath(found) : null;
    }
}
