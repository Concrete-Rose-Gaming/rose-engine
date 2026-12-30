using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Rose.Data;
using Rose.Generators;

namespace Rose.Editor;

/// <summary>A compile error, and where in which script.</summary>
internal sealed record ScriptProblem(string File, int Line, string Message)
{
    public override string ToString() => Line > 0 ? $"{Path.GetFileName(File)}, line {Line}: {Message}" : Message;
}

/// <summary>
/// Turns a project's scripts into an assembly, inside the editor: nobody needs the .NET SDK to make a game. Runs the
/// same source generator the engine's own build uses, so a script's public fields can be saved and edited.
/// </summary>
internal static unsafe class ScriptCompiler
{
    internal const string Usings = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Numerics;
        global using Rose;
        global using Rose.Data;
        global using Rose.Render;
        global using Rose.Scenes;
        global using Rose.Scripting;
        """;
    internal const string ToolUsings = """

        global using System.IO;
        global using Hexa.NET.ImGui;
        global using Rose.Editing;
        """;

    /// <summary>The version of C# that scripts are written in, as project files call it.</summary>
    internal static string Language => LanguageVersion.Latest.MapSpecifiedToEffectiveVersion().ToDisplayString();

    private static readonly Lazy<IReadOnlyList<MetadataReference>> References = new(() => FindReferences(
        "System.Private.CoreLib", "System.Runtime", "System.Collections", "System.Collections.Concurrent", "System.Collections.Immutable", "System.Console",
        "System.Linq", "System.Memory", "System.Numerics.Vectors", "System.ObjectModel", "System.Runtime.Extensions", "System.Runtime.InteropServices",
        "System.Text.Json", "System.Text.RegularExpressions", "System.Threading", "System.Threading.Tasks", "System.Diagnostics.Debug", "netstandard",
        "Rose.Core", "Rose.Engine", "Rose.Scenes", "Rose.Lua", "SDL3-CS"));
    private static readonly Lazy<IReadOnlyList<MetadataReference>> ToolReferences = new(() => FindReferences("Rose.Editing", "Hexa.NET.ImGui", "HexaGen.Runtime"));

    /// <param name="forEditor">Tools, which may use the editor as well.</param>
    /// <param name="scripts">The project's scripts, for tools to use.</param>
    public static (byte[]? Assembly, IReadOnlyList<ScriptProblem> Problems) Compile(IEnumerable<string> folders, bool forEditor = false, byte[]? scripts = null)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText(forEditor ? Usings + ToolUsings : Usings, parse) };
        var walk = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden };
        List<string> Files(string ending) => folders.Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFiles(folder, "*" + ending, walk).Order(StringComparer.Ordinal)).ToList();
        var (files, lua) = (Files(".cs"), Files(LuaScripts.Extension));
        if (files.Count + lua.Count == 0) return (null, []);
        if (forEditor && lua.Count > 0) return (null, lua.Select(f => new ScriptProblem(f, 1, "tools for the editor are written in C#")).ToList());
        // Without its class, every script that uses one with a mistake would seem to have one too.
        var (classes, mistakes) = LuaScripts.Read(lua);
        if (mistakes.Count > 0) return (null, mistakes);
        foreach (var (file, code) in classes) trees.Add(CSharpSyntaxTree.ParseText(SourceText.From(code, System.Text.Encoding.UTF8), parse, file));
        foreach (var file in files)
            trees.Add(CSharpSyntaxTree.ParseText(SourceText.From(File.ReadAllText(file), System.Text.Encoding.UTF8), parse, file));

        // Named by what is in it: two versions of an assembly with one name confuse the debugger, and a server and its players
        // tell by the name whether they have the same scripts, also when each was built on another computer.
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\0', trees.Select(t => t.ToString().ReplaceLineEndings("\n")))));
        IEnumerable<MetadataReference> references = References.Value;
        if (forEditor) references = references.Concat(ToolReferences.Value);
        if (scripts is not null) references = references.Append(MetadataReference.CreateFromImage(scripts));
        var compilation = CSharpCompilation.Create($"{(forEditor ? "Tools" : "Scripts")}_{Convert.ToHexStringLower(hash.AsSpan(0, 16))}", trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug, nullableContextOptions: NullableContextOptions.Annotations));
        CSharpGeneratorDriver.Create([new DataAssetGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var generatorProblems);

        using var output = new MemoryStream();
        var result = generated.Emit(output, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded));
        // The generator's messages say what to do about it, so they come before the compiler's consequences of the same mistake.
        var problems = generatorProblems.Concat(result.Diagnostics).Where(d => d.Severity == DiagnosticSeverity.Error)
            // The generator's locations are not in a syntax tree, but do have a path.
            .Select(d => (Message: d.GetMessage(), Place: d.Location.GetLineSpan()))
            .Select(d => new ScriptProblem(d.Place.Path ?? "", string.IsNullOrEmpty(d.Place.Path) ? 0 : d.Place.StartLinePosition.Line + 1, d.Message))
            .Distinct().ToList();
        // The only mistake that a script in Lua can still have here, and what comes of it means nothing in Lua.
        foreach (var unknown in result.Diagnostics.Where(d => d.Id is "CS0246" or "CS0234" && d.Location.GetLineSpan().Path.EndsWith(LuaScripts.Extension, StringComparison.Ordinal)).ToList())
        {
            var place = unknown.Location.GetMappedLineSpan();
            var file = unknown.Location.GetLineSpan().Path;
            problems.RemoveAll(p => p.File == file);
            problems.Add(new ScriptProblem(file, place.StartLinePosition.Line + 1, $"there is no class of data called '{unknown.Location.SourceTree!.GetText().ToString(unknown.Location.SourceSpan)}'"));
        }
        return result.Success && problems.Count == 0 ? (output.ToArray(), []) : (null, problems);
    }

    /// <summary>
    /// The runtime's and engine's assemblies as the compiler wants them, read from memory: in the released editor they
    /// are packed inside its executable, with no files to point at.
    /// </summary>
    private static List<MetadataReference> FindReferences(params string[] names)
    {
        var list = new List<MetadataReference>();
        foreach (var name in names)
        {
            Assembly assembly;
            try { assembly = Assembly.Load(new AssemblyName(name)); }
            catch (FileNotFoundException) { continue; }
            if (assembly.TryGetRawMetadata(out var blob, out var length))
                list.Add(AssemblyMetadata.Create(ModuleMetadata.CreateFromMetadata((nint)blob, length)).GetReference(display: name));
        }
        return list;
    }
}

/// <summary>The compiled scripts in use. Loading new ones lets go of the old.</summary>
internal sealed class ScriptHost
{
    private AssemblyLoadContext? _context;

    public Assembly? Assembly { get; private set; }
    /// <summary>The project's tools for the editor.</summary>
    public Assembly? Tools { get; private set; }

    public void Load(byte[]? scripts, byte[]? tools)
    {
        Unload();
        _context = new AssemblyLoadContext("scripts", isCollectible: true);
        Assembly = Add(scripts);
        Tools = Add(tools);

        Assembly? Add(byte[]? bytes)
        {
            if (bytes is null) return null;
            var assembly = _context.LoadFromStream(new MemoryStream(bytes));
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            return assembly;
        }
    }

    public void Unload()
    {
        foreach (var assembly in new[] { Assembly, Tools }) if (assembly is not null) DataTypes.Forget(assembly);
        (Assembly, Tools) = (null, null);
        if (_context is null) return;
        Rose.Scripting.LuaWorld.Forget();
        _context.Unload();
        _context = null;
    }
}
