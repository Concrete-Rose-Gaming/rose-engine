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
    private const string ToolClass = "Rose.Editing.EditorTool";
    private const string SharedAttribute = "Rose.Scenes.SharedAttribute";
    private const string StructInterface = "Rose.Data.IDataStruct";
    private const string IgnoreAttribute = "Rose.Data.DataIgnoreAttribute";
    private const string TipAttribute = "Rose.Data.DataTipAttribute";
    private const string RangeAttribute = "Rose.Data.DataRangeAttribute";
    private const string LinesAttribute = "Rose.Data.DataLinesAttribute";
    private const string KindAttribute = "Rose.Data.DataKindAttribute";
    private const string ColorAttribute = "Rose.Data.DataColorAttribute";
    private const string WasAttribute = "Rose.Data.DataWasAttribute";
    private const string SceneObjectClass = "Rose.Scenes.SceneObject";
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
        // A script needs no attribute: every class deriving from Behaviour is one, or from EditorTool.
        var behaviours = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => node is ClassDeclarationSyntax { BaseList: not null },
            static (ctx, ct) => ctx.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)ctx.Node, ct) is INamedTypeSymbol t
                && (DerivesFrom(t, BehaviourClass) || DerivesFrom(t, ToolClass))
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
        /// <summary>For a saved game, which holds more kinds of fields than a scene: see <see cref="StateStatement"/>.</summary>
        public bool State;
    }

    internal static DataModel Analyze(INamedTypeSymbol type, SyntaxNode node, bool isStruct)
    {
        var fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "");
        var location = LocationInfo.From(node is TypeDeclarationSyntax td ? td.Identifier.GetLocation() : node.GetLocation());
        var model = new DataModel { HintName = SafeHint(fullName) + "." + ReplicationGenerator.Fnv1a32(fullName).ToString("x8") + ".Data.g.cs" };
        // What a script works out in a property of its own, such as the health that it keeps elsewhere, is not a setting. Reading it before the
        // script is in a scene could fail, too.
        var isScript = DerivesFrom(type, BehaviourClass) || DerivesFrom(type, ToolClass);
        var what = isStruct ? "[DataStruct] struct" : isScript ? "Script" : "[DataAsset] class";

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
                    when p.RefKind == RefKind.None && (!isScript || ReplicationGenerator.IsAutoProperty(p)):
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
            AppendWas(body, member, "");
            if (hint is not null) body.Append("        visitor.Hint(").Append(hint).AppendLine(");");
            if (byRef) body.Append("        ").AppendLine(stmt);
            else body.Append("        { var __t = ").Append(access).Append("; ").Append(stmt).Append(' ').Append(access).AppendLine(" = __t; }");
        }
        model.Diagnostics.AddRange(e.Diagnostics);
        if (e.Diagnostics.Count > 0) return model;
        var shared = DerivesFrom(type, BehaviourClass) ? Shared(e, type, location) : "";
        model.Diagnostics.AddRange(e.Diagnostics);
        if (e.Diagnostics.Count > 0) return model;
        var state = DerivesFrom(type, BehaviourClass) ? State(e, type) : null;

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
        if (state is not null)
        {
            sb.AppendLine();
            sb.Append("    public override void VisitState(").Append(V).AppendLine("IDataVisitor visitor)");
            sb.AppendLine("    {").AppendLine("        base.VisitState(visitor);").Append(state).AppendLine("    }");
        }
        if (shared.Length > 0)
        {
            sb.AppendLine();
            sb.Append("    public override void VisitShared(").Append(V).AppendLine("IDataVisitor visitor)");
            sb.AppendLine("    {").AppendLine("        base.VisitShared(visitor);").Append(shared).AppendLine("    }");
        }
        foreach (var (field, members) in e.Enums)
            sb.Append("    private static readonly ").Append(V).Append("DataEnum ").Append(field).Append(" = new(").Append(members).AppendLine(");");
        if (registers)
        {
            sb.AppendLine();
            sb.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
            // Named per type: a data class deriving from another has one of its own.
            sb.Append("    internal static void __RoseRegisterData_").Append(ReplicationGenerator.Fnv1a32(fullName).ToString("x8")).AppendLine("()").AppendLine("    {")
                .Append("        ").Append(V).Append("DataTypes.Register<").Append(t).Append(">(").Append(Literal(fullName)).AppendLine(");");
            // Without a dot it is another name in the same namespace, as when only the class was renamed.
            var space = type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString() + ".";
            foreach (var name in NamesBefore(type))
                sb.Append("        ").Append(V).Append("DataTypes.Renamed(").Append(Literal(name.IndexOf('.') >= 0 ? name : space + name)).Append(", ").Append(Literal(fullName)).AppendLine(");");
            sb.AppendLine("    }");
        }
        sb.AppendLine("}");
        model.Source = sb.ToString();
        return model;
    }

    /// <summary>
    /// What a script remembers besides its data: fields and automatic properties that are private or marked
    /// [DataIgnore], but not both. What a saved game cannot hold is left out without a word: the script makes it again in OnLoaded.
    /// </summary>
    private static string State(Emitter e, INamedTypeSymbol type)
    {
        e.State = true;
        var body = new StringBuilder();
        // A class and the one it derives from can each have a private field with the same name.
        var prefix = type.BaseType!.ToDisplayString() == BehaviourClass ? "" : type.Name + ".";
        foreach (var member in type.GetMembers())
        {
            if (member.IsStatic || member.IsImplicitlyDeclared) continue;
            var ignored = member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == IgnoreAttribute);
            var shown = member.DeclaredAccessibility == Accessibility.Public;
            string? stmt;
            var target = "this." + Escape(member.Name);
            var label = Literal(prefix + member.Name);
            switch (member)
            {
                case IFieldSymbol { IsConst: false, IsFixedSizeBuffer: false, RefKind: RefKind.None } f when shown == ignored:
                    stmt = f.IsReadOnly ? Contents(e, f.Type, label, target) : Statement(e, f.Type, "visitor", label, target, 0);
                    break;
                case IPropertySymbol { IsIndexer: false, RefKind: RefKind.None, SetMethod: { IsInitOnly: false } set, GetMethod: not null } p when ReplicationGenerator.IsAutoProperty(p):
                    var data = shown && !ignored && set.DeclaredAccessibility == Accessibility.Public && p.GetMethod.DeclaredAccessibility == Accessibility.Public;
                    if (data || (!shown && ignored)) continue;
                    stmt = Statement(e, p.Type, "visitor", label, "__t", 0) is { } inner ? $"{{ var __t = {target}; {inner} {target} = __t; }}" : null;
                    break;
                default:
                    continue;
            }
            if (stmt is null) continue;
            AppendWas(body, member, prefix);
            body.Append("        ").AppendLine(stmt);
        }
        return body.ToString();
    }

    private static IEnumerable<string> NamesBefore(ISymbol symbol) => symbol.GetAttributes()
        .Where(a => a.AttributeClass?.ToDisplayString() == WasAttribute && a.ConstructorArguments.Length == 1)
        .Select(a => a.ConstructorArguments[0].Value as string).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!);

    private static void AppendWas(StringBuilder body, ISymbol member, string prefix)
    {
        foreach (var name in NamesBefore(member))
            body.Append("        visitor.Was(").Append(Literal(prefix + member.Name.TrimStart('@'))).Append(", ").Append(Literal(prefix + name)).AppendLine(");");
    }

    /// <summary>The fields marked [Shared], public or not. They hold what a scene file can hold.</summary>
    private static string Shared(Emitter e, INamedTypeSymbol type, LocationInfo? location)
    {
        var body = new StringBuilder();
        foreach (var f in type.GetMembers().OfType<IFieldSymbol>())
        {
            if (!f.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == SharedAttribute)) continue;
            var stmt = f.IsStatic || f.IsConst || f.IsReadOnly ? null : Statement(e, f.Type, "visitor", Literal(f.Name), "this." + Escape(f.Name), 0);
            if (stmt is not null) body.Append("        ").AppendLine(stmt);
            else e.Diagnostics.Add(new DiagnosticInfo(DataDiagnostics.NotShareable, LocationInfo.From(f.Locations.FirstOrDefault()) ?? location, type.Name, f.Name, f.Type.ToDisplayString()));
        }
        return body.ToString();
    }

    /// <summary>A readonly collection keeps being the same one: what is in it is replaced.</summary>
    private static string? Contents(Emitter e, ITypeSymbol type, string label, string target)
    {
        if (type is not INamedTypeSymbol { IsGenericType: true }) return null;
        var add = type.OriginalDefinition.ToDisplayString() switch
        {
            "System.Collections.Generic.List<T>" or "System.Collections.Generic.HashSet<T>" => $"{target}.Add(__x);",
            "System.Collections.Generic.Dictionary<TKey, TValue>" => $"{target}[__x.Key] = __x.Value;",
            _ => null,
        };
        if (add is null || Statement(e, type, "visitor", label, "__c", 0) is not { } inner) return null;
        return $"if ({target} is not null) {{ var __c = {target}; {inner} if (__c is not null && !object.ReferenceEquals(__c, {target})) {{ {target}.Clear(); foreach (var __x in __c) {add} }} }}";
    }

    /// <summary>
    /// The types only a saved game holds: objects and components of the scene (by number), values that can be missing, and
    /// more kinds of collections. The same code writes and reads, so it changes a field only when the visitor changed something.
    /// </summary>
    private static string? StateStatement(Emitter e, ITypeSymbol type, string visitor, string label, string target, int depth)
    {
        const string S = "global::Rose.Scenes.SavedState.";
        var name = type.OriginalDefinition.ToDisplayString();
        var full = type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        if (name == SceneObjectClass || name == BehaviourClass || DerivesFrom(type, BehaviourClass))
        {
            var find = name == SceneObjectClass ? "Object(" : $"Component<{full}>(";
            return $"{{ var __o{depth} = {S}NameOf({target}); var __n{depth} = __o{depth}; {visitor}.Field({label}, ref __n{depth}); if (__n{depth} != __o{depth}) {target} = {S}{find}this, __n{depth}); }}";
        }

        string h = "__h" + depth, v = "__v" + depth, l = "__l" + depth, was = "__w" + depth;
        // Within a list a missing collection becomes an empty one.
        string? Optional(string has, string some, string? inner, string back) => inner is null ? null
            : depth > 0 ? $"{{ var {v} = {some}; {inner} {back} }}"
            : $"{{ bool {h} = {has}; {visitor}.Field({label} + \"?\", ref {h}); if ({h}) {{ var {v} = {some}; {inner} {back} }} else {target} = null; }}";

        // A value that can be missing is a list of one or none, because a list's item is written as a single thing.
        if (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T || (type.SpecialType == SpecialType.System_String && depth == 0))
        {
            var isText = type.SpecialType == SpecialType.System_String;
            var some = isText ? type.WithNullableAnnotation(NullableAnnotation.NotAnnotated) : ((INamedTypeSymbol)type).TypeArguments[0];
            var someType = some.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            return List(e, some, visitor, label, l, depth) is not { } one ? null
                : $"{{ var {l} = new global::System.Collections.Generic.List<{someType}>(); if ({target} is {{ }} {v}) {l}.Add({v}); var {was} = {l}; {one} if (!object.ReferenceEquals({l}, {was})) {target} = {l}.Count > 0 ? {l}[0] : null; }}";
        }

        var arguments = type is INamedTypeSymbol { IsGenericType: true } g ? g.TypeArguments : default;
        // Everything else becomes a list on the way, and is made again only from a list that is not the one it gave.
        string? AsList(ITypeSymbol item, string from, string make)
        {
            var itemType = item.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var list = List(e, item, visitor, label, l, depth);
            return list is null ? null : Optional($"{target} is not null", target, $"var {l} = {v} is null ? new global::System.Collections.Generic.List<{itemType}>() : {from}; var {was} = {l}; {list} if ({v} is null || !object.ReferenceEquals({l}, {was})) {target} = {make};", "");
        }
        switch (name)
        {
            case "System.Collections.Generic.List<T>":
                return AsList(arguments[0], v, l);
            case "System.Collections.Generic.HashSet<T>":
                return AsList(arguments[0], $"global::System.Linq.Enumerable.ToList({v})", $"new {full}({l})");
            case "System.Collections.Generic.Dictionary<TKey, TValue>":
            {
                string k = "__k" + depth, x = "__x" + depth;
                var keys = List(e, arguments[0], visitor, $"{label} + \".keys\"", k, depth);
                var values = List(e, arguments[1], visitor, $"{label} + \".values\"", x, depth);
                if (keys is null || values is null || depth > 0) return null; // two things, not one
                return Optional($"{target} is not null", $"{target} ?? new {full}()",
                    $"var {k} = global::System.Linq.Enumerable.ToList({v}.Keys); var {x} = global::System.Linq.Enumerable.ToList({v}.Values); var {was} = {k}; {keys} {values} "
                    + $"if ({target} is null || !object.ReferenceEquals({k}, {was})) {{ {v} = new {full}(); for (int __i{depth} = 0; __i{depth} < {k}.Count && __i{depth} < {x}.Count; __i{depth}++) {v}[{k}[__i{depth}]] = {x}[__i{depth}]; {target} = {v}; }}", "");
            }
        }
        if (type is IArrayTypeSymbol { Rank: 1 } array)
            return AsList(array.ElementType, $"global::System.Linq.Enumerable.ToList({v})", $"{l}.ToArray()");
        return null;
    }

    private static string? List(Emitter e, ITypeSymbol item, string visitor, string label, string target, int depth)
    {
        string v = "v" + depth, l = "l" + depth, x = "item" + depth;
        var inner = Statement(e, item, v, l, x, depth + 1);
        if (inner is null) return null;
        var itemType = item.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return $"{visitor}.List<{itemType}>({label}, ref {target}, {(e.State ? "" : "static ")}({V}IDataVisitor {v}, string {l}, ref {itemType} {x}) => {{ {inner} }});";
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
        if (e.State && StateStatement(e, type, visitor, label, target, depth) is { } more) return more;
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
            return List(e, list.TypeArguments[0], visitor, label, target, depth);
        return null;
    }

    private static string? Hint(ISymbol member)
    {
        string? tip = null;
        float? min = null, max = null;
        bool lines = false, color = false;
        byte kind = 0;
        foreach (var a in member.GetAttributes())
        {
            var n = a.AttributeClass?.ToDisplayString();
            if (n == TipAttribute && a.ConstructorArguments.Length == 1) tip = a.ConstructorArguments[0].Value as string;
            if (n == LinesAttribute) lines = true;
            if (n == ColorAttribute) color = true;
            if (n == KindAttribute && a.ConstructorArguments.Length == 1) kind = Convert.ToByte(a.ConstructorArguments[0].Value, CultureInfo.InvariantCulture);
            if (n == RangeAttribute && a.ConstructorArguments.Length == 2)
            {
                min = Convert.ToSingle(a.ConstructorArguments[0].Value, CultureInfo.InvariantCulture);
                max = Convert.ToSingle(a.ConstructorArguments[1].Value, CultureInfo.InvariantCulture);
            }
        }
        if (tip is null && min is null && !lines && !color && kind == 0) return null;
        return $"new {V}DataHint({(tip is null ? "null" : Literal(tip))}, {Float(min ?? 0)}, {Float(max ?? 0)}, {(min is null ? "false" : "true")}{(lines ? ", Lines: true" : "")}{(color ? ", Color: true" : "")}{(kind == 0 ? "" : $", Kind: (global::Rose.AssetKind){kind}")})";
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
    public static readonly DiagnosticDescriptor NotShareable = new("RSG030", "Field cannot be [Shared]",
        "'{1}' of {0} cannot be [Shared]: it has type '{2}', or is static or readonly (use numbers, bool, string, enums, Vector2-4, AssetId, data assets, [DataStruct] structs or List<> of these)",
        Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor ReadOnlyField = new("RSG025", "Data field is readonly",
        "'{1}' of {0} is readonly, so it cannot be loaded or edited; remove readonly or mark it [DataIgnore]", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor ReadOnlyStruct = new("RSG026", "Data struct is readonly",
        "[DataStruct] '{0}' cannot be readonly: loading and the inspector write its fields", Category, DiagnosticSeverity.Error, true);
}
