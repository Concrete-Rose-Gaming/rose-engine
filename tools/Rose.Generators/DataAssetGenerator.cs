using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Rose.Generators;

/// <summary>
/// Writes <c>VisitData</c> for every <c>[DataAsset]</c> partial class and <c>[DataStruct]</c> partial struct: one call
/// on an <c>IDataVisitor</c> per public field or settable property. The JSON reader and writer and the inspector all
/// work through it, so nothing reflects at runtime. Each data asset class also registers itself by name when its
/// assembly loads.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class DataAssetGenerator : IIncrementalGenerator
{
    public const string AssetAttribute = "Rose.Data.DataAssetAttribute";
    public const string StructAttribute = "Rose.Data.DataStructAttribute";
    private const string BaseClass = "Rose.Data.DataAsset";
    private const string BehaviourClass = "Rose.Scenes.Behaviour";
    private const string StructInterface = "Rose.Data.IDataStruct";
    private const string IgnoreAttribute = "Rose.Data.DataIgnoreAttribute";
    private const string TipAttribute = "Rose.Data.DataTipAttribute";
    private const string RangeAttribute = "Rose.Data.DataRangeAttribute";
    private const string LinesAttribute = "Rose.Data.DataLinesAttribute";
    private const string V = "global::Rose.Data.";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var assets = context.SyntaxProvider.ForAttributeWithMetadataName(
            AssetAttribute,
            static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
            static (ctx, _) => Analyze((INamedTypeSymbol)ctx.TargetSymbol, ctx.TargetNode, isStruct: false));
        var structs = context.SyntaxProvider.ForAttributeWithMetadataName(
            StructAttribute,
            static (node, _) => node is StructDeclarationSyntax or RecordDeclarationSyntax,
            static (ctx, _) => Analyze((INamedTypeSymbol)ctx.TargetSymbol, ctx.TargetNode, isStruct: true));
        // A script needs no attribute: every class deriving from Behaviour is one.
        var behaviours = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => node is ClassDeclarationSyntax { BaseList: not null },
            static (ctx, ct) => ctx.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)ctx.Node, ct) is INamedTypeSymbol t
                && DerivesFrom(t, BehaviourClass)
                && !t.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == AssetAttribute)
                && t.GetMembers("DataTypeName").IsEmpty // written by hand
                // Written in several parts, only one of them makes the code.
                && t.DeclaringSyntaxReferences.Select(r => r.GetSyntax(ct)).OfType<ClassDeclarationSyntax>().First(c => c.BaseList is not null) == ctx.Node
                    ? Analyze(t, ctx.Node, isStruct: false) : null)
            .Where(static m => m is not null).Select(static (m, _) => m!);
        foreach (var provider in new[] { assets, structs, behaviours })
        {
            context.RegisterSourceOutput(provider, static (spc, m) =>
            {
                foreach (var d in m.Diagnostics) spc.ReportDiagnostic(d.Create());
                if (m.Source is not null) spc.AddSource(m.HintName, m.Source);
            });
        }
    }

    internal sealed class DataModel
    {
        public string HintName = "";
        public string? Source;
        public List<DiagnosticInfo> Diagnostics = new();
    }

    private sealed class Emitter
    {
        public readonly List<(string Field, string Members)> Enums = new();
        public readonly List<DiagnosticInfo> Diagnostics = new();
        public LocationInfo? Location;
        public string TypeName = "";
    }

    internal static DataModel Analyze(INamedTypeSymbol type, SyntaxNode node, bool isStruct)
    {
        var fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "");
        var location = LocationInfo.From(node is TypeDeclarationSyntax td ? td.Identifier.GetLocation() : node.GetLocation());
        var model = new DataModel { HintName = SafeHint(fullName) + "." + ReplicationGenerator.Fnv1a32(fullName).ToString("x8") + ".Data.g.cs" };
        var what = isStruct ? "[DataStruct] struct" : DerivesFrom(type, BehaviourClass) ? "Script" : "[DataAsset] class";

        var partial = type.DeclaringSyntaxReferences.All(r => r.GetSyntax() is TypeDeclarationSyntax t && t.Modifiers.Any(SyntaxKind.PartialKeyword));
        if (!partial) model.Diagnostics.Add(new DiagnosticInfo(DataDiagnostics.NotPartial, location, what, type.Name));
        if (type.ContainingType is not null || type.TypeParameters.Length > 0)
            model.Diagnostics.Add(new DiagnosticInfo(DataDiagnostics.NestedOrGeneric, location, what, type.Name));
        if (isStruct && type.IsReadOnly) model.Diagnostics.Add(new DiagnosticInfo(DataDiagnostics.ReadOnlyStruct, location, type.Name));
        if (isStruct && type.IsRefLikeType) model.Diagnostics.Add(new DiagnosticInfo(DataDiagnostics.NestedOrGeneric, location, what, type.Name));
        var registers = false;
        if (!isStruct)
        {
            if (!DerivesFrom(type, BaseClass)) model.Diagnostics.Add(new DiagnosticInfo(DataDiagnostics.NotDataAsset, location, type.Name));
            registers = !type.IsAbstract;
            if (registers && !type.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public))
                model.Diagnostics.Add(new DiagnosticInfo(DataDiagnostics.NoConstructor, location, type.Name));
        }
        if (model.Diagnostics.Count > 0) return model;

        var e = new Emitter { Location = location, TypeName = type.Name };
        var target = isStruct ? "value." : "this.";
        var body = new StringBuilder();
        if (!isStruct && type.BaseType is { } b && b.ToDisplayString() != BaseClass)
            body.AppendLine("        base.VisitData(visitor);");
        foreach (var member in type.GetMembers())
        {
            if (member.IsStatic || member.IsImplicitlyDeclared || member.DeclaredAccessibility != Accessibility.Public) continue;
            if (member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == IgnoreAttribute)) continue;
            ITypeSymbol memberType;
            bool byRef;
            switch (member)
            {
                case IFieldSymbol { IsConst: false } f:
                    if (f.IsReadOnly)
                    {
                        e.Diagnostics.Add(new DiagnosticInfo(DataDiagnostics.ReadOnlyField, LocationInfo.From(f.Locations.FirstOrDefault()) ?? location, type.Name, f.Name));
                        continue;
                    }
                    if (f.IsFixedSizeBuffer || f.RefKind != RefKind.None) goto default;
                    (memberType, byRef) = (f.Type, true);
                    break;
                case IPropertySymbol { IsIndexer: false, GetMethod.DeclaredAccessibility: Accessibility.Public, SetMethod: { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false } } p
                    when p.RefKind == RefKind.None:
                    (memberType, byRef) = (p.Type, false);
                    break;
                default:
                    continue;
            }
            var label = Literal(member.Name.TrimStart('@'));
            var access = target + Escape(member.Name);
            var hint = Hint(member);
            var stmt = Statement(e, memberType, "visitor", label, byRef ? access : "__t", 0);
            if (stmt is null)
            {
                e.Diagnostics.Add(new DiagnosticInfo(DataDiagnostics.UnsupportedType, LocationInfo.From(member.Locations.FirstOrDefault()) ?? location,
                    type.Name, member.Name, memberType.ToDisplayString()));
                continue;
            }
            if (hint is not null) body.Append("        visitor.Hint(").Append(hint).AppendLine(");");
            if (byRef) body.Append("        ").AppendLine(stmt);
            else body.Append("        { var __t = ").Append(access).Append("; ").Append(stmt).Append(' ').Append(access).AppendLine(" = __t; }");
        }
        model.Diagnostics.AddRange(e.Diagnostics);
        if (e.Diagnostics.Count > 0) return model;

        var t = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated> by Rose.Generators. Do not edit. </auto-generated>");
        sb.AppendLine("#nullable disable");
        sb.AppendLine("#pragma warning disable CS0612, CS0618, CS0420, CA2255 // obsolete and volatile fields; the registration is a module initializer on purpose");
        if (!type.ContainingNamespace.IsGlobalNamespace)
            sb.Append("namespace ").Append(type.ContainingNamespace.ToDisplayString()).AppendLine(";").AppendLine();
        var keyword = type.IsRecord ? (isStruct ? "record struct" : "record") : isStruct ? "struct" : "class";
        sb.Append("partial ").Append(keyword).Append(' ').Append(Escape(type.Name));
        if (isStruct) sb.Append(" : ").Append(V).Append("IDataStruct<").Append(t).Append('>');
        sb.AppendLine();
        sb.AppendLine("{");
        if (isStruct)
        {
            sb.Append("    static void ").Append(V).Append("IDataStruct<").Append(t).Append(">.VisitData(ref ").Append(t).Append(" value, ").Append(V).AppendLine("IDataVisitor visitor)");
        }
        else
        {
            sb.Append("    public override string DataTypeName => ").Append(Literal(fullName)).AppendLine(";");
            sb.AppendLine();
            sb.Append("    public override void VisitData(").Append(V).AppendLine("IDataVisitor visitor)");
        }
        sb.AppendLine("    {");
        sb.Append(body);
        sb.AppendLine("    }");
        foreach (var (field, members) in e.Enums)
            sb.Append("    private static readonly ").Append(V).Append("DataEnum ").Append(field).Append(" = new(").Append(members).AppendLine(");");
        if (registers)
        {
            sb.AppendLine();
            sb.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
            // Named per type: a data class deriving from another has one of its own.
            sb.Append("    internal static void __RoseRegisterData_").Append(ReplicationGenerator.Fnv1a32(fullName).ToString("x8")).Append("() => ").Append(V).Append("DataTypes.Register<").Append(t).Append(">(").Append(Literal(fullName)).AppendLine(");");
        }
        sb.AppendLine("}");
        model.Source = sb.ToString();
        return model;
    }

    /// <summary>Before a wide number goes back into a narrow field: ask the visitor what to do if it does not fit. Empty when it always does.</summary>
    private static string Fit(ITypeSymbol type, string visitor, string label, string n, string wide)
    {
        (long Min, long Max)? range = type.SpecialType switch
        {
            SpecialType.System_Byte => (byte.MinValue, byte.MaxValue),
            SpecialType.System_SByte => (sbyte.MinValue, sbyte.MaxValue),
            SpecialType.System_Int16 => (short.MinValue, short.MaxValue),
            SpecialType.System_UInt16 or SpecialType.System_Char => (ushort.MinValue, ushort.MaxValue),
            SpecialType.System_Int32 => (int.MinValue, int.MaxValue),
            SpecialType.System_UInt32 => (uint.MinValue, uint.MaxValue),
            _ => null, // long holds it, or it is a ulong, which goes through as its bits
        };
        return range is not { } r ? "" : $"if ({n} < ({r.Min}L) || {n} > {r.Max}L) {n} = ({wide}){visitor}.OutOfRange({label}, {n}, {r.Min}L, {r.Max}L); ";
    }

    /// <summary>The statement that visits <paramref name="target"/> (something that can be passed by ref), or null when its type cannot be data.</summary>
    private static string? Statement(Emitter e, ITypeSymbol type, string visitor, string label, string target, int depth)
    {
        if (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T) return null; // int? and the like: a field always has a value
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean:
            case SpecialType.System_Int32:
            case SpecialType.System_Int64:
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_String:
                return $"{visitor}.Field({label}, ref {target});";
            case SpecialType.System_Byte:
            case SpecialType.System_SByte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Char:
                return $"{{ int __n = {target}; {visitor}.Field({label}, ref __n); {Fit(type, visitor, label, "__n", "int")}{target} = unchecked(({type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})__n); }}";
            case SpecialType.System_UInt32:
            case SpecialType.System_UInt64:
                return $"{{ long __n = unchecked((long){target}); {visitor}.Field({label}, ref __n); {Fit(type, visitor, label, "__n", "long")}{target} = unchecked(({type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})__n); }}";
        }
        var name = type.OriginalDefinition.ToDisplayString();
        var full = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        if (name is "System.Numerics.Vector2" or "System.Numerics.Vector3" or "System.Numerics.Vector4" or "Rose.AssetId")
            return $"{visitor}.Field({label}, ref {target});";
        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum } en)
        {
            var info = "__RoseDataEnum_" + ReplicationGenerator.Fnv1a32(full).ToString("x8");
            if (e.Enums.All(x => x.Field != info)) e.Enums.Add((info, EnumMembers(en)));
            return $"{{ long __raw = unchecked((long){target}); {visitor}.Enum({label}, ref __raw, {info}); {Fit(en.EnumUnderlyingType!, visitor, label, "__raw", "long")}{target} = unchecked(({full})__raw); }}";
        }
        if (type.TypeKind == TypeKind.Class && type is INamedTypeSymbol && (type.OriginalDefinition.ToDisplayString() == BaseClass || DerivesFrom(type, BaseClass)))
            return $"{visitor}.Reference<{type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>({label}, ref {target});";
        if (type is INamedTypeSymbol { TypeKind: TypeKind.Struct } st
            && (st.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == StructAttribute)
                || st.AllInterfaces.Any(i => i.OriginalDefinition.ToDisplayString().StartsWith(StructInterface + "<", StringComparison.Ordinal))))
            return $"{visitor}.Struct<{full}>({label}, ref {target});";
        if (type is INamedTypeSymbol { IsGenericType: true } list && name == "System.Collections.Generic.List<T>")
        {
            var item = list.TypeArguments[0];
            string v = "v" + depth, l = "l" + depth, x = "item" + depth;
            var inner = Statement(e, item, v, l, x, depth + 1);
            if (inner is null) return null;
            var itemType = item.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            return $"{visitor}.List<{itemType}>({label}, ref {target}, static ({V}IDataVisitor {v}, string {l}, ref {itemType} {x}) => {{ {inner} }});";
        }
        return null;
    }

    private static string? Hint(ISymbol member)
    {
        string? tip = null;
        float? min = null, max = null;
        var lines = false;
        foreach (var a in member.GetAttributes())
        {
            var n = a.AttributeClass?.ToDisplayString();
            if (n == TipAttribute && a.ConstructorArguments.Length == 1) tip = a.ConstructorArguments[0].Value as string;
            if (n == LinesAttribute) lines = true;
            if (n == RangeAttribute && a.ConstructorArguments.Length == 2)
            {
                min = Convert.ToSingle(a.ConstructorArguments[0].Value, CultureInfo.InvariantCulture);
                max = Convert.ToSingle(a.ConstructorArguments[1].Value, CultureInfo.InvariantCulture);
            }
        }
        if (tip is null && min is null && !lines) return null;
        return $"new {V}DataHint({(tip is null ? "null" : Literal(tip))}, {Float(min ?? 0)}, {Float(max ?? 0)}, {(min is null ? "false" : "true")}{(lines ? ", true" : "")})";
    }

    private static string EnumMembers(INamedTypeSymbol e)
    {
        var names = new List<string>();
        var values = new List<string>();
        foreach (var f in e.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue))
        {
            names.Add(Literal(f.Name));
            values.Add(Convert.ToString(unchecked(f.ConstantValue switch { ulong u => (long)u, var v => Convert.ToInt64(v, CultureInfo.InvariantCulture) }), CultureInfo.InvariantCulture) + "L");
        }
        var flags = e.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.FlagsAttribute") ? "true" : "false";
        return $"new string[] {{ {string.Join(", ", names)} }}, new long[] {{ {string.Join(", ", values)} }}, {flags}";
    }

    private static bool DerivesFrom(ITypeSymbol type, string baseName)
    {
        for (var b = type.BaseType; b is not null; b = b.BaseType)
            if (b.ToDisplayString() == baseName) return true;
        return false;
    }

    private static string Float(float f)
    {
        if (float.IsPositiveInfinity(f)) return "float.PositiveInfinity";
        if (float.IsNegativeInfinity(f)) return "float.NegativeInfinity";
        if (float.IsNaN(f)) return "float.NaN";
        return f.ToString("R", CultureInfo.InvariantCulture) + "f";
    }

    private static string Literal(string s) => SymbolDisplay.FormatLiteral(s, quote: true);

    private static string Escape(string identifier) =>
        SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None ? "@" + identifier : identifier;

    private static string SafeHint(string name) => new string(name.Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_').ToArray());
}

internal static class DataDiagnostics
{
    private const string Category = "Rose.Data";
    public static readonly DiagnosticDescriptor NotPartial = new("RSG020", "Data type must be partial",
        "{0} '{1}' must be declared partial so its code can be generated", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor NestedOrGeneric = new("RSG021", "Data type must be top-level and non-generic",
        "{0} '{1}' must be a top-level, non-generic type", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor NotDataAsset = new("RSG022", "Data asset must derive from DataAsset",
        "[DataAsset] class '{0}' must derive from Rose.Data.DataAsset", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor NoConstructor = new("RSG023", "Data asset needs a parameterless constructor",
        "[DataAsset] class '{0}' needs a public parameterless constructor, so assets can be created when they load", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor UnsupportedType = new("RSG024", "Unsupported data field type",
        "'{1}' of {0} has type '{2}', which data cannot hold (use numbers, bool, string, enums, Vector2-4, AssetId, data assets, [DataStruct] structs or List<> of these), or mark it [DataIgnore]",
        Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor ReadOnlyField = new("RSG025", "Data field is readonly",
        "'{1}' of {0} is readonly, so it cannot be loaded or edited; remove readonly or mark it [DataIgnore]", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor ReadOnlyStruct = new("RSG026", "Data struct is readonly",
        "[DataStruct] '{0}' cannot be readonly: loading and the inspector write its fields", Category, DiagnosticSeverity.Error, true);
}
