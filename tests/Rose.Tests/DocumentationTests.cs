using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rose.Editor;

namespace Rose.Tests;

/// <summary>What a code editor says about the engine: everything that scripts can use has a description, and each of its parameters too.</summary>
public sealed class DocumentationTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-described-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("Rose.Core")]
    [InlineData("Rose.Engine")]
    [InlineData("Rose.Scenes")]
    [InlineData("Rose.Lua")]
    [InlineData("Rose.Editing")]
    public void EverythingThatScriptsCanUseIsDescribed(string name)
    {
        // From the files that go into a project, so that it is also a test of those being there.
        var folder = EditorProject.ReferenceFolder;
        var described = XDocument.Load(Path.Combine(folder, name + ".xml")).Descendants("member").ToDictionary(m => m.Attribute("name")!.Value);
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var assembly = MetadataReference.CreateFromFile(Path.Combine(folder, name + ".dll"));
        var others = Directory.EnumerateFiles(folder, "*.dll").Where(f => Path.GetFileNameWithoutExtension(f) != name).Concat(Directory.EnumerateFiles(runtime, "System*.dll"))
            .Select(f => (MetadataReference)MetadataReference.CreateFromFile(f));
        var symbols = (IAssemblySymbol)CSharpCompilation.Create("all", references: others.Append(assembly)).GetAssemblyOrModuleSymbol(assembly)!;
        var (missing, seen) = (new List<string>(), 0);
        Namespace(symbols.GlobalNamespace);
        Assert.True(missing.Count == 0, $"Say in a /// comment what these do:\n{string.Join('\n', missing)}");
        Assert.True(seen > (name == "Rose.Lua" ? 5 : 20), $"only {seen} things were looked at");

        void Namespace(INamespaceSymbol space)
        {
            foreach (var type in space.GetTypeMembers()) Type(type);
            foreach (var inner in space.GetNamespaceMembers()) Namespace(inner);
        }

        void Type(INamedTypeSymbol type)
        {
            if (!Visible(type)) return;
            // A record's own constructor, and that of a class whose parameters stand behind its name, are described with the type.
            Check(type, type.DelegateInvokeMethod?.Parameters ?? (type.IsRecord ? Positional(type) : []));
            if (type.TypeKind == TypeKind.Delegate) return; // the rest of it is made by the compiler
            foreach (var member in type.GetMembers().Where(m => Visible(m) && !m.Name.StartsWith('<')))
                switch (member)
                {
                    case INamedTypeSymbol inner: Type(inner); break;
                    case IMethodSymbol { MethodKind: MethodKind.Constructor, Parameters.Length: > 0 } c when !type.IsRecord:
                        if (Texts(c) is null && c.Parameters.All(p => Has(Texts(type), p.Name))) break;
                        Check(c, c.Parameters);
                        break;
                    case IMethodSymbol { MethodKind: MethodKind.Ordinary, IsOverride: false } m when !Made(m): Check(m, m.Parameters); break;
                    case IPropertySymbol { IsOverride: false } p:
                        // Those from the parameters of a record are described there.
                        if (!(type.IsRecord && Has(Texts(type), p.Name))) Check(p, p.Parameters);
                        break;
                    case IFieldSymbol or IEventSymbol: Check(member, []); break;
                }
        }

        void Check(ISymbol symbol, IEnumerable<IParameterSymbol> parameters)
        {
            seen++;
            var texts = Texts(symbol);
            if (texts?.Element("inheritdoc") is not null) return;
            if (string.IsNullOrWhiteSpace(texts?.Element("summary")?.Value) && texts?.Element("summary")?.HasElements != true) missing.Add(symbol.ToDisplayString());
            missing.AddRange(parameters.Where(p => !Has(texts, p.Name)).Select(p => $"{symbol.ToDisplayString()}: the parameter {p.Name}"));
        }

        XElement? Texts(ISymbol symbol) => described.GetValueOrDefault(symbol.GetDocumentationCommentId()!);
        static bool Has(XElement? texts, string parameter) => texts?.Elements("param").Any(p => p.Attribute("name")?.Value == parameter) == true;
        static bool Visible(ISymbol symbol) => symbol.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal;
        static bool Made(ISymbol symbol) => symbol.GetAttributes().Any(a => a.AttributeClass?.Name == "CompilerGeneratedAttribute");
        static IEnumerable<IParameterSymbol> Positional(INamedTypeSymbol record) =>
            record.GetMembers("Deconstruct").OfType<IMethodSymbol>().Where(Made).MaxBy(m => m.Parameters.Length)?.Parameters ?? [];
    }

    [Fact]
    public void AProjectBringsWhatOtherCodeEditorsNeed()
    {
        var project = EditorProject.Create(Path.Combine(_folder, "game"), "Cave: Two", Path.Combine(AppContext.BaseDirectory, "Built", "Editor", "Templates", "2D"));
        project.Build();
        var solution = project.Solution!;
        Assert.Equal("Cave_ Two.sln", Path.GetFileName(solution));
        Assert.True(File.Exists(Path.Combine(project.Scripts, "Scripts.csproj")));
        Assert.True(File.Exists(Path.Combine(project.Root, ".rose", "Engine", "Rose.Scenes.xml")));
        Assert.False(Directory.Exists(project.Tools));
        Assert.DoesNotContain("Tools", File.ReadAllText(solution));

        // Scripts in Lua are classes to those in C#.
        project.CreateScript("Door", lua: true);
        project.Build();
        var door = Path.Combine(project.Root, ".rose", "Engine", "Lua", "Door.cs");
        Assert.Contains("class Door", File.ReadAllText(door));
        File.Delete(Path.Combine(project.Scripts, "Door.lua"));
        project.Build();
        Assert.False(File.Exists(door));

        // The first tool brings a project of its own.
        project.CreateTool("Row");
        project.Build();
        Assert.True(File.Exists(Path.Combine(project.Tools, "Tools.csproj")));
        Assert.Contains("Tools.csproj", File.ReadAllText(solution));

        // What somebody changed stays, and so does a solution under another name. The engine's files follow the editor.
        var scripts = Path.Combine(project.Scripts, "Scripts.csproj");
        File.WriteAllText(scripts, "mine");
        File.WriteAllText(solution, "mine");
        File.Move(solution, Path.Combine(project.Root, "Mine.sln"));
        var usings = Path.Combine(project.Root, ".rose", "Engine", "Scripts.cs");
        File.WriteAllText(usings, "old");
        project.Build();
        Assert.Equal("mine", File.ReadAllText(scripts));
        Assert.Equal("Mine.sln", Path.GetFileName(Assert.Single(Directory.GetFiles(project.Root, "*.sln"))));
        Assert.Equal("mine", File.ReadAllText(project.Solution!));
        Assert.Equal(ScriptCompiler.Usings, File.ReadAllText(usings));
    }
}
