using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Rose.Generators;

/// <summary>
/// Emits <c>IReplicatedComponent&lt;T&gt;</c> for every <c>[Replicated]</c> partial struct: per-field delta
/// encoding (a changed bit, then the value), quantization, equality and a layout hash, plus one
/// <c>ReplicatedComponents.Register</c> helper per assembly. Nothing here uses reflection at runtime.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ReplicationGenerator : IIncrementalGenerator
{
    public const string AttributeName = "Rose.Sim.ReplicatedAttribute";
    public const string InspectAttributeName = "Rose.Sim.InspectAttribute";
    private const string QuantizeName = "Rose.Sim.QuantizeAttribute";
    public const string ServerRpcName = "Rose.Sim.ServerRpcAttribute";
    public const string ClientRpcName = "Rose.Sim.ClientRpcAttribute";

    internal enum RpcKind { None, ToServer, ToClient }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var components = context.SyntaxProvider.ForAttributeWithMetadataName(
            AttributeName,
            static (node, _) => node is StructDeclarationSyntax or RecordDeclarationSyntax,
            static (ctx, _) => Analyze((INamedTypeSymbol)ctx.TargetSymbol, ctx.TargetNode, ctx.Attributes[0]));

        context.RegisterSourceOutput(components, static (spc, c) =>
        {
            foreach (var d in c.Diagnostics) spc.ReportDiagnostic(d.Create());
            if (c.Source is not null) spc.AddSource(c.HintName, c.Source);
        });

        var inspectOnly = context.SyntaxProvider.ForAttributeWithMetadataName(
            InspectAttributeName,
            static (node, _) => node is StructDeclarationSyntax or RecordDeclarationSyntax,
            static (ctx, _) => AnalyzeInspect((INamedTypeSymbol)ctx.TargetSymbol, ctx.TargetNode));

        context.RegisterSourceOutput(inspectOnly, static (spc, c) =>
        {
            if (c is null) return;
            foreach (var d in c.Diagnostics) spc.ReportDiagnostic(d.Create());
            if (c.Source is not null) spc.AddSource(c.HintName, c.Source);
        });

        var inspectAll = inspectOnly.Collect().Combine(components.Collect()).Combine(context.CompilationProvider);
        context.RegisterSourceOutput(inspectAll, static (spc, pair) =>
        {
            var ((inspect, replicated), compilation) = pair;
            var names = replicated.Where(c => c.Source is not null).Select(c => (c.FullName, c.TypeRef))
                .Concat(inspect.Where(c => c is { Source: not null }).Select(c => (c!.FullName, c.TypeRef)))
                .OrderBy(c => c.FullName, StringComparer.Ordinal).ToList();
            if (names.Count == 0) return;
            var assembly = compilation.AssemblyName ?? "Game";
            var ns = SafeNamespace(assembly);
            // The inspector registry is a convenience: if its name is taken, skip it rather than fail a build that compiled before.
            if (RegistryClashes(spc, compilation, ns, "InspectableComponents", report: false)) return;
            spc.AddSource("InspectableComponents.g.cs", EmitInspectRegistry(assembly, ns, names));
        });

        var toServer = context.SyntaxProvider.ForAttributeWithMetadataName(
            ServerRpcName,
            static (node, _) => node is StructDeclarationSyntax or RecordDeclarationSyntax,
            static (ctx, _) => Analyze((INamedTypeSymbol)ctx.TargetSymbol, ctx.TargetNode, ctx.Attributes[0], RpcKind.ToServer));
        var toClient = context.SyntaxProvider.ForAttributeWithMetadataName(
            ClientRpcName,
            static (node, _) => node is StructDeclarationSyntax or RecordDeclarationSyntax,
            static (ctx, _) => Analyze((INamedTypeSymbol)ctx.TargetSymbol, ctx.TargetNode, ctx.Attributes[0], RpcKind.ToClient));
        foreach (var rpcs in new[] { toServer, toClient })
        {
            context.RegisterSourceOutput(rpcs, static (spc, c) =>
            {
                foreach (var d in c.Diagnostics) spc.ReportDiagnostic(d.Create());
                if (c.Source is not null) spc.AddSource(c.HintName, c.Source);
            });
        }
        var allRpcs = toServer.Collect().Combine(toClient.Collect()).Combine(context.CompilationProvider);
        context.RegisterSourceOutput(allRpcs, static (spc, pair) =>
        {
            var ((up, down), compilation) = pair;
            var list = up.AddRange(down);
            if (list.Length == 0) return;
            var assembly = compilation.AssemblyName ?? "Game";
            // A struct marked both ways already reported RSG012 and appears twice; keep one.
            var valid = list.Where(c => c.Source is not null).GroupBy(c => c.FullName).Select(g => g.First())
                .OrderBy(c => c.FullName, StringComparer.Ordinal).ToList();
            foreach (var group in valid.GroupBy(c => c.Id).Where(g => g.Count() > 1))
            {
                var names = string.Join(", ", group.Select(c => c.FullName));
                foreach (var c in group)
                    spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.DuplicateRpcId, c.Location?.Create(), group.Key, names));
            }
            var ns = SafeNamespace(assembly);
            if (RegistryClashes(spc, compilation, ns, "RpcMessages", report: true)) return;
            spc.AddSource("RpcMessages.g.cs", EmitRpcRegistry(assembly, ns, valid));
        });

        var all = components.Collect().Combine(context.CompilationProvider);
        context.RegisterSourceOutput(all, static (spc, pair) =>
        {
            var (list, compilation) = pair;
            var assembly = compilation.AssemblyName ?? "Game";
            var valid = list.Where(c => c.Source is not null).OrderBy(c => c.FullName, StringComparer.Ordinal).ToList();
            foreach (var group in valid.GroupBy(c => c.Id).Where(g => g.Count() > 1))
            {
                var names = string.Join(", ", group.Select(c => c.FullName));
                foreach (var c in group)
                    spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.DuplicateId, c.Location?.Create(), group.Key, names));
            }
            if (valid.Count == 0 && list.Length == 0) return;
            var ns = SafeNamespace(assembly);
            if (RegistryClashes(spc, compilation, ns, "ReplicatedComponents", report: true)) return;
            spc.AddSource("ReplicatedComponents.g.cs", EmitRegistry(assembly, ns, valid));
        });
    }

    /// <summary>
    /// The registries live in a namespace named after the assembly; a type with that name (or a type
    /// named like the registry there) would make the generated code ambiguous.
    /// </summary>
    private static bool RegistryClashes(SourceProductionContext spc, Compilation compilation, string ns, string registry, bool report)
    {
        var parts = ns.Replace("@", "").Split('.');
        for (var i = 1; i <= parts.Length; i++)
        {
            var prefix = string.Join(".", parts, 0, i);
            if (compilation.GetTypeByMetadataName(prefix) is not null)
            {
                if (report) spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.RegistryClash, null, prefix, ns + "." + registry));
                return true;
            }
        }
        if (compilation.GetTypeByMetadataName(ns.Replace("@", "") + "." + registry) is not null)
        {
            if (report) spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.RegistryClash, null, ns + "." + registry, ns + "." + registry));
            return true;
        }
        return false;
    }

    // ---- analysis ----

    internal static ComponentModel Analyze(INamedTypeSymbol type, SyntaxNode node, AttributeData attribute, RpcKind rpc = RpcKind.None)
    {
        var diagnostics = new List<DiagnosticInfo>();
        var subject = (rpc switch { RpcKind.ToServer => "[ServerRpc]", RpcKind.ToClient => "[ClientRpc]", _ => "[Replicated]" }) + " struct '" + type.Name + "'";
        var location = LocationInfo.From(node is TypeDeclarationSyntax td ? td.Identifier.GetLocation() : node.GetLocation());
        var fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "");
        var model = new ComponentModel { FullName = fullName, TypeRef = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), Location = location, HintName = SafeHint(fullName) + "." + Fnv1a32(fullName).ToString("x8") + (rpc == RpcKind.None ? ".Replicated.g.cs" : ".Rpc.g.cs"), Rpc = rpc };

        var isPartial = node is TypeDeclarationSyntax decl && decl.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword));
        if (!isPartial) diagnostics.Add(new DiagnosticInfo(Diagnostics.NotPartial, location, subject));
        if (type.ContainingType is not null || type.IsGenericType)
            diagnostics.Add(new DiagnosticInfo(Diagnostics.NestedOrGeneric, location, subject));
        if (type.IsReadOnly) diagnostics.Add(new DiagnosticInfo(Diagnostics.ReadOnly, location, subject, "the struct"));
        if (type.IsRefLikeType) diagnostics.Add(new DiagnosticInfo(Diagnostics.UnsupportedType, location, subject, "(ref struct)", "ref struct"));

        ushort explicitId = 0;
        byte scope = 0;
        foreach (var arg in attribute.NamedArguments)
        {
            if (arg.Key == "Id" && arg.Value.Value is ushort id) explicitId = id;
            if (arg.Key == "Scope" && arg.Value.Value is byte s) scope = s;
            if (arg.Key == "Delivery" && arg.Value.Value is byte d) model.Delivery = d;
        }
        if (rpc != RpcKind.None && type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is ServerRpcName)
            && type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is ClientRpcName))
            diagnostics.Add(new DiagnosticInfo(Diagnostics.RpcBothWays, location, type.Name));
        model.Scope = scope;
        model.Id = explicitId != 0 ? explicitId : DeriveId(fullName);

        var fields = new List<FieldModel>();
        foreach (var member in type.GetMembers())
        {
            if (member is IPropertySymbol { IsStatic: false } prop && prop.GetMethod is not null && IsAutoProperty(prop))
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.AutoProperty, LocationInfo.From(prop.Locations.FirstOrDefault()), subject, prop.Name));
                continue;
            }
            if (member is not IFieldSymbol field || field.IsStatic || field.IsConst || field.IsImplicitlyDeclared) continue;
            var fieldLocation = LocationInfo.From(field.Locations.FirstOrDefault());
            if (field.IsReadOnly) diagnostics.Add(new DiagnosticInfo(Diagnostics.ReadOnly, fieldLocation, subject, "field " + field.Name));

            float? step = null;
            foreach (var a in field.GetAttributes())
            {
                if (a.AttributeClass?.ToDisplayString() != QuantizeName) continue;
                var value = a.ConstructorArguments.Length == 1 ? a.ConstructorArguments[0].Value : null;
                var f = value switch { float x => x, double x => (float)x, int x => x, _ => float.NaN };
                if (!(f > 0) || float.IsInfinity(f))
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.BadQuantize, fieldLocation, field.Name, "the step must be a positive, finite number"));
                else step = f;
            }

            var kind = Classify(field.Type, out var underlying);
            if (kind == FieldKind.Unsupported)
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.UnsupportedType, fieldLocation, subject, field.Name, field.Type.ToDisplayString()));
                continue;
            }
            if (step is not null && kind is not (FieldKind.Float or FieldKind.Double or FieldKind.Vector2 or FieldKind.Vector3))
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.BadQuantize, fieldLocation, field.Name, "only float, double, Vector2 and Vector3 fields can be quantized"));
                step = null;
            }
            fields.Add(new FieldModel(Escape(field.Name), kind, step, field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), underlying, EnumMembers(field.Type)));
        }
        model.Fields = fields;

        var layout = new StringBuilder();
        foreach (var f in fields) layout.Append(f.Name).Append(':').Append(f.Kind).Append(':').Append(f.Underlying ?? "").Append(':')
            .Append(f.Step?.ToString("R", CultureInfo.InvariantCulture) ?? "-").Append(';');
        model.LayoutHash = Fnv1a32(layout.ToString());

        model.Diagnostics = diagnostics;
        if (diagnostics.Count == 0)
        {
            model.Namespace = type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString();
            model.Name = Escape(type.Name);
            model.IsRecord = type.IsRecord;
            model.Source = rpc == RpcKind.None ? Emit(model) : EmitRpc(model);
        }
        return model;
    }

    internal static bool IsAutoProperty(IPropertySymbol prop) =>
        prop.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, prop));

    internal enum FieldKind { Unsupported, Bool, Byte, SByte, Int16, UInt16, Int32, UInt32, Int64, UInt64, Float, Double, Vector2, Vector3, NetId }

    private static FieldKind Classify(ITypeSymbol type, out string? underlying)
    {
        underlying = null;
        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } u })
        {
            underlying = u.ToDisplayString();
            var k = Classify(u, out _);
            return k is FieldKind.Bool or FieldKind.Float or FieldKind.Double ? FieldKind.Unsupported : k;
        }
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean: return FieldKind.Bool;
            case SpecialType.System_Byte: return FieldKind.Byte;
            case SpecialType.System_SByte: return FieldKind.SByte;
            case SpecialType.System_Int16: return FieldKind.Int16;
            case SpecialType.System_UInt16: return FieldKind.UInt16;
            case SpecialType.System_Int32: return FieldKind.Int32;
            case SpecialType.System_UInt32: return FieldKind.UInt32;
            case SpecialType.System_Int64: return FieldKind.Int64;
            case SpecialType.System_UInt64: return FieldKind.UInt64;
            case SpecialType.System_Single: return FieldKind.Float;
            case SpecialType.System_Double: return FieldKind.Double;
        }
        return type.ToDisplayString() switch
        {
            "System.Numerics.Vector2" => FieldKind.Vector2,
            "System.Numerics.Vector3" => FieldKind.Vector3,
            "Rose.Sim.NetId" => FieldKind.NetId,
            _ => FieldKind.Unsupported,
        };
    }

    // ---- emit ----

    private const string Codec = "global::Rose.Sim.FieldCodec";

    private static string Emit(ComponentModel m)
    {
        var t = m.Name!;
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated> by Rose.Generators. Do not edit. </auto-generated>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable CS0420, CS0612, CS0618 // volatile and obsolete fields are read through refs");
        if (m.Namespace is not null) sb.Append("namespace ").Append(m.Namespace).AppendLine(";").AppendLine();
        sb.Append("partial ").Append(m.IsRecord ? "record struct " : "struct ").Append(t)
          .Append(" : global::Rose.Sim.IReplicatedComponent<").Append(t).Append(">, global::Rose.Sim.IInspectable<").Append(t).AppendLine(">");
        sb.AppendLine("{");
        EmitInspectMembers(sb, t, m.FullName, m.Fields);
        sb.Append("    public static ushort ReplicationId => ").Append(m.Id).AppendLine(";");
        sb.Append("    public static string ReplicationName => \"").Append(m.FullName).AppendLine("\";");
        sb.Append("    public static uint ReplicationLayoutHash => ").Append(m.LayoutHash).AppendLine("u;");
        sb.Append("    public static global::Rose.Sim.ReplicationScope ReplicationScope => (global::Rose.Sim.ReplicationScope)").Append(m.Scope).AppendLine(";");
        sb.AppendLine();

        // Quantize
        sb.Append("    public static ").Append(t).Append(" Quantize(in ").Append(t).AppendLine(" value)");
        sb.AppendLine("    {");
        sb.AppendLine("        var result = value;");
        foreach (var f in m.Fields)
            foreach (var (path, scalar) in Scalars(f))
                if (f.Step is { } step && scalar is FieldKind.Float or FieldKind.Double)
                    sb.Append("        result.").Append(path).Append(" = ").Append(Codec).Append(scalar == FieldKind.Float ? ".QuantizeFloat(" : ".QuantizeDouble(")
                      .Append("result.").Append(path).Append(", ").Append(Lit(step)).AppendLine(");");
        sb.AppendLine("        return result;");
        sb.AppendLine("    }");
        sb.AppendLine();

        // Equality
        sb.Append("    public static bool ReplicatedEquals(in ").Append(t).Append(" a, in ").Append(t).AppendLine(" b) =>");
        var terms = m.Fields.SelectMany(f => Scalars(f).Select(s => Equal(s.Scalar, f, "a." + s.Path, "b." + s.Path))).ToList();
        sb.Append("        ").Append(terms.Count == 0 ? "true" : string.Join("\n        && ", terms)).AppendLine(";");
        sb.AppendLine();

        EmitDeltaCodec(sb, m, "public static void WriteDelta", "public static void ReadDelta");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void EmitDeltaCodec(StringBuilder sb, ComponentModel m, string writeSignature, string readSignature)
    {
        var t = m.Name!;
        // WriteDelta
        sb.Append("    ").Append(writeSignature).Append("(global::Rose.Serialization.BitWriter writer, in ").Append(t).Append(" current, in ").Append(t).AppendLine(" baseline)");
        sb.AppendLine("    {");
        foreach (var f in m.Fields)
        {
            foreach (var (path, scalar) in Scalars(f))
            {
                var cur = "current." + path;
                if (scalar == FieldKind.Bool)
                {
                    sb.Append("        writer.WriteBool(").Append(cur).AppendLine(");");
                    continue;
                }
                sb.Append("        if (").Append(Equal(scalar, f, cur, "baseline." + path)).AppendLine(") writer.WriteBool(false);");
                sb.Append("        else { writer.WriteBool(true); ").Append(Write(scalar, f, cur)).AppendLine(" }");
            }
        }
        sb.AppendLine("    }");
        sb.AppendLine();

        // ReadDelta
        sb.Append("    ").Append(readSignature).Append("(ref global::Rose.Serialization.BitReader reader, ref ").Append(t).AppendLine(" value)");
        sb.AppendLine("    {");
        foreach (var f in m.Fields)
        {
            foreach (var (path, scalar) in Scalars(f))
            {
                if (scalar == FieldKind.Bool)
                    sb.Append("        value.").Append(path).AppendLine(" = reader.ReadBool();");
                else
                    sb.Append("        if (reader.ReadBool()) value.").Append(path).Append(" = ").Append(Read(scalar, f)).AppendLine(";");
            }
        }
        sb.AppendLine("    }");
    }

    private static string EmitRpc(ComponentModel m)
    {
        var t = m.Name!;
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated> by Rose.Generators. Do not edit. </auto-generated>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable CS0420, CS0612, CS0618 // volatile and obsolete fields are read through refs");
        if (m.Namespace is not null) sb.Append("namespace ").Append(m.Namespace).AppendLine(";").AppendLine();
        sb.Append("partial ").Append(m.IsRecord ? "record struct " : "struct ").Append(t)
          .Append(" : global::Rose.Sim.IRpcMessage<").Append(t).AppendLine(">");
        sb.AppendLine("{");
        sb.Append("    static ushort global::Rose.Sim.IRpcMessage<").Append(t).Append(">.RpcId => ").Append(m.Id).AppendLine(";");
        sb.Append("    static string global::Rose.Sim.IRpcMessage<").Append(t).Append(">.RpcName => ").Append(SymbolDisplay.FormatLiteral(m.FullName, quote: true)).AppendLine(";");
        sb.Append("    static uint global::Rose.Sim.IRpcMessage<").Append(t).Append(">.RpcLayoutHash => ").Append(m.LayoutHash).AppendLine("u;");
        sb.Append("    static global::Rose.Sim.RpcDirection global::Rose.Sim.IRpcMessage<").Append(t).Append(">.RpcDirection => global::Rose.Sim.RpcDirection.")
          .Append(m.Rpc == RpcKind.ToServer ? "ToServer" : "ToClient").AppendLine(";");
        sb.Append("    static global::Rose.Sim.RpcDelivery global::Rose.Sim.IRpcMessage<").Append(t).Append(">.RpcDelivery => (global::Rose.Sim.RpcDelivery)").Append(m.Delivery).AppendLine(";");
        sb.Append("    static void global::Rose.Sim.IRpcMessage<").Append(t).Append(">.RpcWrite(global::Rose.Serialization.BitWriter writer, in ").Append(t).AppendLine(" value) => __RoseRpcWrite(writer, value, default);");
        sb.Append("    static void global::Rose.Sim.IRpcMessage<").Append(t).Append(">.RpcRead(ref global::Rose.Serialization.BitReader reader, out ").Append(t).AppendLine(" value) { value = default; __RoseRpcRead(ref reader, ref value); }");
        sb.AppendLine();
        EmitDeltaCodec(sb, m, "private static void __RoseRpcWrite", "private static void __RoseRpcRead");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string EmitRpcRegistry(string assembly, string ns, List<ComponentModel> messages)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated> by Rose.Generators. Do not edit. </auto-generated>");
        sb.AppendLine("#nullable enable");
        sb.Append("namespace ").Append(ns).AppendLine(";").AppendLine();
        sb.Append("/// <summary>Every [ServerRpc] and [ClientRpc] message in ").Append(assembly).AppendLine(".</summary>");
        sb.AppendLine("public static class RpcMessages");
        sb.AppendLine("{");
        sb.Append("    public const int Count = ").Append(messages.Count).AppendLine(";");
        sb.AppendLine("    public static global::Rose.Sim.RpcSchema Register(global::Rose.Sim.RpcSchema schema)");
        sb.AppendLine("    {");
        foreach (var c in messages) sb.Append("        schema.Register<").Append(c.TypeRef).AppendLine(">();");
        sb.AppendLine("        return schema;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static IEnumerable<(string Path, FieldKind Scalar)> Scalars(FieldModel f)
    {
        switch (f.Kind)
        {
            case FieldKind.Vector2:
                yield return (f.Name + ".X", FieldKind.Float);
                yield return (f.Name + ".Y", FieldKind.Float);
                break;
            case FieldKind.Vector3:
                yield return (f.Name + ".X", FieldKind.Float);
                yield return (f.Name + ".Y", FieldKind.Float);
                yield return (f.Name + ".Z", FieldKind.Float);
                break;
            default:
                yield return (f.Name, f.Kind);
                break;
        }
    }

    private static string Equal(FieldKind k, FieldModel f, string a, string b) => k switch
    {
        FieldKind.Float or FieldKind.Double => $"{Codec}.SameBits({a}, {b})",
        FieldKind.NetId => $"{a}.Value == {b}.Value",
        _ => $"{a} == {b}",
    };

    private static string Raw(FieldModel f, string expr) => f.Underlying is null ? expr : $"(({f.Underlying}){expr})";

    private static string Write(FieldKind k, FieldModel f, string expr)
    {
        var v = Raw(f, expr);
        return k switch
        {
            FieldKind.Byte => $"writer.WriteByte({v});",
            FieldKind.SByte => $"writer.WriteByte(unchecked((byte){v}));",
            FieldKind.Int16 or FieldKind.Int32 or FieldKind.Int64 => $"writer.WriteVarInt({v});",
            FieldKind.UInt16 or FieldKind.UInt32 or FieldKind.UInt64 => $"writer.WriteVarUInt({v});",
            FieldKind.Float when f.Step is { } s => $"{Codec}.WriteQuantized(writer, {v}, {Lit(s)});",
            FieldKind.Double when f.Step is { } s => $"{Codec}.WriteQuantized(writer, {v}, {Lit(s)});",
            FieldKind.Float => $"writer.WriteFloat({v});",
            FieldKind.Double => $"writer.WriteDouble({v});",
            FieldKind.NetId => $"writer.WriteVarUInt({v}.Value);",
            _ => throw new InvalidOperationException(k.ToString()),
        };
    }

    private static string Read(FieldKind k, FieldModel f)
    {
        var raw = k switch
        {
            FieldKind.Byte => "reader.ReadByte()",
            FieldKind.SByte => "unchecked((sbyte)reader.ReadByte())",
            FieldKind.Int16 => $"{Codec}.ReadInt16(ref reader)",
            FieldKind.UInt16 => $"{Codec}.ReadUInt16(ref reader)",
            FieldKind.Int32 => "reader.ReadVarInt32()",
            FieldKind.UInt32 => "reader.ReadVarUInt32()",
            FieldKind.Int64 => "reader.ReadVarInt()",
            FieldKind.UInt64 => "reader.ReadVarUInt()",
            FieldKind.Float when f.Step is { } s => $"{Codec}.ReadQuantizedFloat(ref reader, {Lit(s)})",
            FieldKind.Double when f.Step is { } s => $"{Codec}.ReadQuantizedDouble(ref reader, {Lit(s)})",
            FieldKind.Float => "reader.ReadFloat()",
            FieldKind.Double => "reader.ReadDouble()",
            FieldKind.NetId => "new global::Rose.Sim.NetId(reader.ReadVarUInt32())",
            _ => throw new InvalidOperationException(k.ToString()),
        };
        return f.Underlying is null ? raw : $"unchecked(({f.TypeName}){raw})";
    }

    private static string Lit(float f) => f.ToString("R", CultureInfo.InvariantCulture) + "f";

    // ---- inspection ----

    private static string? EnumMembers(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Enum } e) return null;
        var names = new List<string>();
        var values = new List<string>();
        foreach (var f in e.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue))
        {
            names.Add(SymbolDisplay.FormatLiteral(f.Name, quote: true));
            values.Add(Convert.ToString(unchecked(f.ConstantValue switch { ulong u => (long)u, var v => Convert.ToInt64(v, CultureInfo.InvariantCulture) }), CultureInfo.InvariantCulture) + "L");
        }
        return $"new string[] {{ {string.Join(", ", names)} }}, new long[] {{ {string.Join(", ", values)} }}";
    }

    private static void EmitInspectMembers(StringBuilder sb, string t, string fullName, IEnumerable<FieldModel> fields)
    {
        // Explicit implementations: a component may have its own members called InspectName or VisitFields.
        sb.Append("    static string global::Rose.Sim.IInspectable<").Append(t).Append(">.InspectName => ").Append(SymbolDisplay.FormatLiteral(fullName, quote: true)).AppendLine(";");
        sb.Append("    static void global::Rose.Sim.IInspectable<").Append(t).Append(">.VisitFields(ref ").Append(t).AppendLine(" value, global::Rose.Sim.IFieldVisitor visitor)");
        sb.AppendLine("    {");
        var enums = new List<(string Field, string Members)>();
        foreach (var f in fields)
        {
            var label = SymbolDisplay.FormatLiteral(f.DisplayName.Length > 0 ? f.DisplayName : f.Name.TrimStart('@'), quote: true);
            if (f.ConstantText is not null)
            {
                sb.Append("        visitor.ReadOnly(").Append(label).Append(", ").Append(SymbolDisplay.FormatLiteral(f.ConstantText, quote: true)).AppendLine(");");
            }
            else if (f.Kind == FieldKind.Unsupported || f.IsReadOnly)
            {
                sb.Append("        visitor.ReadOnly(").Append(label).Append(", global::System.Convert.ToString(value.").Append(f.Name)
                  .AppendLine(", global::System.Globalization.CultureInfo.InvariantCulture) ?? \"null\");");
            }
            else if (f.Underlying is not null && f.EnumMembers is not null)
            {
                var info = "__RoseEnum_" + f.Name.TrimStart('@') + "_" + Fnv1a32(f.Name).ToString("x8");
                enums.Add((info, f.EnumMembers));
                sb.Append("        { long raw = unchecked((long)value.").Append(f.Name).Append("); visitor.Enum(").Append(label).Append(", ref raw, ").Append(info)
                  .Append("); value.").Append(f.Name).Append(" = unchecked((").Append(f.TypeName).Append(")raw); }").AppendLine();
            }
            else
            {
                sb.Append("        visitor.Field(").Append(label).Append(", ref value.").Append(f.Name).AppendLine(");");
            }
        }
        sb.AppendLine("    }");
        foreach (var (field, members) in enums)
            sb.Append("    private static readonly global::Rose.Sim.EnumInfo ").Append(field).Append(" = new(").Append(members).AppendLine(");");
        sb.AppendLine();
    }

    internal static InspectModel? AnalyzeInspect(INamedTypeSymbol type, SyntaxNode node)
    {
        // [Replicated] components are inspectable already; their generated file covers both.
        if (type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == AttributeName)) return null;
        var location = LocationInfo.From(node is TypeDeclarationSyntax td ? td.Identifier.GetLocation() : node.GetLocation());
        var fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "");
        var model = new InspectModel
        {
            FullName = fullName, TypeRef = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), Location = location,
            HintName = SafeHint(fullName) + "." + Fnv1a32(fullName).ToString("x8") + ".Inspect.g.cs",
        };
        var isPartial = node is TypeDeclarationSyntax decl && decl.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword));
        if (!isPartial) model.Diagnostics.Add(new DiagnosticInfo(Diagnostics.InspectNotPartial, location, type.Name));
        if (type.ContainingType is not null || type.IsGenericType || type.IsRefLikeType)
            model.Diagnostics.Add(new DiagnosticInfo(Diagnostics.InspectNestedOrGeneric, location, type.Name));
        if (model.Diagnostics.Count > 0) return model;

        var fields = new List<FieldModel>();
        foreach (var member in type.GetMembers())
        {
            if (member is IPropertySymbol { IsStatic: false, IsIndexer: false, ExplicitInterfaceImplementations.Length: 0 } prop
                && prop.GetMethod is not null && IsAutoProperty(prop))
            {
                fields.Add(new FieldModel(Escape(prop.Name), FieldKind.Unsupported, null, "", null, null, true));
                continue;
            }
            if (member is not IFieldSymbol field || field.IsStatic || field.IsConst || field.IsImplicitlyDeclared) continue;
            if (field.Type is IPointerTypeSymbol or IFunctionPointerTypeSymbol || field.IsFixedSizeBuffer)
            {
                fields.Add(new FieldModel(Escape(field.Name), FieldKind.Unsupported, null, "", null, null, true, ConstantText: field.IsFixedSizeBuffer ? "(fixed buffer)" : "(pointer)"));
                continue;
            }
            var kind = Classify(field.Type, out var underlying);
            var readOnly = field.IsReadOnly || type.IsReadOnly || field.RefKind != RefKind.None;
            fields.Add(new FieldModel(Escape(field.Name), kind, null, field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), underlying, EnumMembers(field.Type), readOnly));
        }

        var t = Escape(type.Name);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated> by Rose.Generators. Do not edit. </auto-generated>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable CS0420, CS0612, CS0618 // volatile and obsolete fields are read through refs");
        if (!type.ContainingNamespace.IsGlobalNamespace) sb.Append("namespace ").Append(type.ContainingNamespace.ToDisplayString()).AppendLine(";").AppendLine();
        sb.Append("partial ").Append(type.IsRecord ? "record struct " : "struct ").Append(t)
          .Append(" : global::Rose.Sim.IInspectable<").Append(t).AppendLine(">");
        sb.AppendLine("{");
        EmitInspectMembers(sb, t, fullName, fields);
        sb.AppendLine("}");
        model.Source = sb.ToString();
        return model;
    }

    private static string EmitInspectRegistry(string assembly, string ns, List<(string FullName, string TypeRef)> components)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated> by Rose.Generators. Do not edit. </auto-generated>");
        sb.AppendLine("#nullable enable");
        sb.Append("namespace ").Append(ns).AppendLine(";").AppendLine();
        sb.Append("/// <summary>Every [Replicated] or [Inspect] component in ").Append(assembly).AppendLine(", for the entity inspector.</summary>");
        sb.AppendLine("public static class InspectableComponents");
        sb.AppendLine("{");
        sb.Append("    public const int Count = ").Append(components.Count).AppendLine(";");
        sb.AppendLine("    public static global::Rose.Sim.ComponentInspectors Register(global::Rose.Sim.ComponentInspectors inspectors)");
        sb.AppendLine("    {");
        foreach (var c in components) sb.Append("        inspectors.Register<").Append(c.TypeRef).AppendLine(">();");
        sb.AppendLine("        return inspectors;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string EmitRegistry(string assembly, string ns, List<ComponentModel> components)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated> by Rose.Generators. Do not edit. </auto-generated>");
        sb.AppendLine("#nullable enable");
        sb.Append("namespace ").Append(ns).AppendLine(";").AppendLine();
        sb.Append("/// <summary>Every [Replicated] component in ").Append(assembly).AppendLine(".</summary>");
        sb.AppendLine("public static class ReplicatedComponents");
        sb.AppendLine("{");
        sb.Append("    public const int Count = ").Append(components.Count).AppendLine(";");
        sb.AppendLine("    public static global::Rose.Sim.ReplicationSchema Register(global::Rose.Sim.ReplicationSchema schema)");
        sb.AppendLine("    {");
        foreach (var c in components) sb.Append("        schema.Register<").Append(c.TypeRef).AppendLine(">();");
        sb.AppendLine("        return schema;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string SafeNamespace(string assembly)
    {
        var parts = assembly.Split('.').Select(p =>
        {
            var chars = p.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray();
            var s = new string(chars);
            if (s.Length == 0 || char.IsDigit(s[0])) s = "_" + s;
            return SyntaxFacts.GetKeywordKind(s) != SyntaxKind.None ? "@" + s : s;
        });
        return string.Join(".", parts);
    }

    private static string Escape(string identifier) =>
        SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None ? "@" + identifier : identifier;

    private static string SafeHint(string name) => new string(name.Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_').ToArray());

    /// <summary>Same as Rose.Serialization.StableHash.Fnv1a32 (both bytes of each UTF-16 char).</summary>
    internal static uint Fnv1a32(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash ^= (byte)c;
            hash *= 16777619;
            hash ^= (byte)(c >> 8);
            hash *= 16777619;
        }
        return hash;
    }

    internal static ushort DeriveId(string fullName)
    {
        var h = Fnv1a32(fullName);
        var id = (ushort)((h >> 16) ^ (h & 0xFFFF));
        return id == 0 ? (ushort)1 : id;
    }
}

internal sealed class ComponentModel
{
    public string FullName = "";
    public string TypeRef = "";
    public string HintName = "";
    public string? Namespace;
    public string? Name;
    public bool IsRecord;
    public ushort Id;
    public byte Scope;
    public byte Delivery;
    public ReplicationGenerator.RpcKind Rpc;
    public uint LayoutHash;
    public List<FieldModel> Fields = new();
    public List<DiagnosticInfo> Diagnostics = new();
    public LocationInfo? Location;
    public string? Source;
}

internal sealed class InspectModel
{
    public string FullName = "";
    public string TypeRef = "";
    public string HintName = "";
    public LocationInfo? Location;
    public string? Source;
    public List<DiagnosticInfo> Diagnostics = new();
}

internal sealed record FieldModel(string Name, ReplicationGenerator.FieldKind Kind, float? Step, string TypeName, string? Underlying, string? EnumMembers = null, bool IsReadOnly = false, string DisplayName = "", string? ConstantText = null);

internal sealed record LocationInfo(string Path, Microsoft.CodeAnalysis.Text.TextSpan Span, Microsoft.CodeAnalysis.Text.LinePositionSpan Lines)
{
    public static LocationInfo? From(Location? l) =>
        l is null || l.SourceTree is null ? null : new LocationInfo(l.SourceTree.FilePath, l.SourceSpan, l.GetLineSpan().Span);
    public Location Create() => Location.Create(Path, Span, Lines);
}

internal sealed record DiagnosticInfo(DiagnosticDescriptor Descriptor, LocationInfo? Location, params object[] Args)
{
    public Diagnostic Create() => Diagnostic.Create(Descriptor, Location?.Create(), Args);
}

internal static class Diagnostics
{
    private const string Category = "Rose.Replication";
    public static readonly DiagnosticDescriptor NotPartial = new("RSG001", "Replicated component must be partial",
        "{0} must be declared partial so its serializer can be generated", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor NestedOrGeneric = new("RSG002", "Replicated component must be top-level and non-generic",
        "{0} must be a top-level, non-generic type", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor UnsupportedType = new("RSG003", "Unsupported replicated field type",
        "Field '{1}' of {0} has unsupported type '{2}' (use bool, integers, enums, float, double, Vector2, Vector3 or NetId)", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor ReadOnly = new("RSG004", "Replicated component must be mutable",
        "{0}: {1} cannot be readonly, the deserializer writes it", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor BadQuantize = new("RSG005", "Invalid [Quantize]",
        "[Quantize] on '{0}': {1}", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor AutoProperty = new("RSG006", "Replicated component uses an auto-property",
        "{0}: use a field instead of auto-property '{1}'", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor RegistryClash = new("RSG008", "Replication registry name clash",
        "The type '{0}' clashes with the generated registry '{1}' (named after the assembly); rename the type or the assembly", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor InspectNotPartial = new("RSG009", "Inspectable component must be partial",
        "[Inspect] struct '{0}' must be declared partial so its field visitor can be generated", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor InspectNestedOrGeneric = new("RSG010", "Inspectable component must be top-level and non-generic",
        "[Inspect] struct '{0}' must be a top-level, non-generic, non-ref struct", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor DuplicateRpcId = new("RSG011", "Duplicate RPC id",
        "RPC id {0} is used by more than one message ({1}); give one an explicit Id", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor RpcBothWays = new("RSG012", "RPC marked both ways",
        "'{0}' cannot be both [ServerRpc] and [ClientRpc]; use two message types", Category, DiagnosticSeverity.Error, true);
    public static readonly DiagnosticDescriptor DuplicateId = new("RSG007", "Duplicate replication id",
        "Replication id {0} is used by more than one component ({1}); give one an explicit [Replicated(Id = ...)]", Category, DiagnosticSeverity.Error, true);
}
