using Rose.Forge;

// forge build --content Engine=src/Rose.Engine/Content --content Game=games/Sandbox/Content --out Built
//             [--codegen-mount Game --codegen games/Sandbox/Assets.g.cs --namespace Sandbox] [--budget-mb 200]
if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("usage: forge build --content Mount=dir [...] --out dir [--codegen-mount M --codegen file.cs --namespace NS] [--budget-mb N]");
    return args.Length == 0 ? 2 : 0;
}
if (args[0] != "build")
{
    Console.Error.WriteLine($"unknown command '{args[0]}'");
    return 2;
}

try
{
var roots = new List<ContentRoot>();
string? outDir = null, codegen = null, codegenMount = null;
var ns = "Game";
long budget = 0;
for (var i = 1; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
    switch (args[i])
    {
        case "--content":
            var v = Next();
            var eq = v.IndexOf('=');
            if (eq <= 0) { Console.Error.WriteLine($"--content wants Mount=dir, got '{v}'"); return 2; }
            roots.Add(new ContentRoot(v[..eq], v[(eq + 1)..]));
            break;
        case "--out": outDir = Next(); break;
        case "--codegen": codegen = Next(); break;
        case "--codegen-mount": codegenMount = Next(); break;
        case "--namespace": ns = Next(); break;
        case "--budget-mb":
            var raw = Next();
            if (!double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var mb) || mb < 0)
                throw new ArgumentException($"--budget-mb wants a number of megabytes, got '{raw}'");
            budget = (long)(mb * 1024 * 1024);
            break;
        default: Console.Error.WriteLine($"unknown option '{args[i]}'"); return 2;
    }
}
if (roots.Count == 0 || outDir is null)
{
    Console.Error.WriteLine("build needs at least one --content and an --out");
    return 2;
}

var result = new ContentBuilder().Build(new BuildOptions
{
    Roots = roots, OutputDirectory = outDir, CodegenPath = codegen, CodegenMount = codegenMount ?? (codegen is null ? null : roots[^1].Mount),
    CodegenNamespace = ns, BudgetBytes = budget,
}, Console.Out);

foreach (var e in result.Errors) Console.Error.WriteLine($"error: {e}");
return result.Succeeded ? 0 : 1;
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine($"error: {ex.Message}");
    return 2;
}
