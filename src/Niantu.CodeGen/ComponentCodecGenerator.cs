using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Niantu.CodeGen;

/// <summary>
/// Generates one <c>IComponentCodec&lt;T&gt;</c> per struct annotated with
/// [Component("Name")]: canonical snapshot JSON (fields in declaration order),
/// schema metadata and field accessors for query paths. This is what keeps
/// Niantu.Core free of reflection and NativeAOT-ready.
/// </summary>
[Generator]
public sealed class ComponentCodecGenerator : IIncrementalGenerator
{
    private const string ComponentAttributeMetadataName = "Niantu.Core.ComponentAttribute";

    private static readonly DiagnosticDescriptor UnsupportedFieldType = new(
        "NIANTU001",
        "Unsupported component field type",
        "Component '{0}' field '{1}' has unsupported type '{2}'; supported: bool, string, and numeric primitives",
        "Niantu.CodeGen",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnwritableField = new(
        "NIANTU002",
        "Component field is read-only",
        "Component '{0}' field '{1}' is not writable; component fields must be writable to restore from snapshots",
        "Niantu.CodeGen",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnsupportedShape = new(
        "NIANTU003",
        "Unsupported component shape",
        "Component '{0}' cannot be generated: {1}",
        "Niantu.CodeGen",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var components = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                ComponentAttributeMetadataName,
                static (node, _) => node is StructDeclarationSyntax,
                static (ctx, _) => ReadComponent(ctx))
            .Where(static info => info is not null)
            .Select(static (info, _) => info!)
            .Collect();

        context.RegisterSourceOutput(components, static (spc, items) => Generate(spc, items));
    }

    private static ComponentInfo? ReadComponent(GeneratorAttributeSyntaxContext context)
    {
        if (context.TargetSymbol is not INamedTypeSymbol type) return null;

        var location = type.Locations.FirstOrDefault() ?? Location.None;
        if (type.IsGenericType || type.TypeParameters.Length > 0)
            return ComponentInfo.Failed(type.Name, "generic structs are not supported", location);

        var attributeName = context.Attributes.Length > 0 && context.Attributes[0].ConstructorArguments.Length > 0
            ? context.Attributes[0].ConstructorArguments[0].Value as string
            : null;

        var fields = new List<FieldInfo>();
        foreach (var member in type.GetMembers())
        {
            if (member is not IFieldSymbol field) continue;
            if (field.IsImplicitlyDeclared || field.IsStatic || field.IsConst) continue;
            if (field.DeclaredAccessibility != Accessibility.Public) continue;

            if (field.IsReadOnly)
                return ComponentInfo.Failed(type.Name, $"field '{field.Name}' is read-only", location, field.Name);

            if (!TryMapType(field.Type, out var kind, out var friendlyName))
                return ComponentInfo.Failed(
                    type.Name,
                    $"field '{field.Name}' has unsupported type '{field.Type.ToDisplayString()}'",
                    location,
                    field.Name,
                    field.Type.ToDisplayString());

            fields.Add(new FieldInfo(field.Name, kind, friendlyName, DocComment(field)));
        }

        return new ComponentInfo(
            attributeName ?? type.Name,
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            type.Name,
            type.ContainingNamespace.IsGlobalNamespace
                ? string.Empty
                : type.ContainingNamespace.ToDisplayString(),
            type.DeclaredAccessibility == Accessibility.Public,
            fields.ToArray(),
            Error: null);
    }

    private static bool TryMapType(ITypeSymbol type, out string kind, out string friendlyName)
    {
        kind = string.Empty;
        friendlyName = type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean: kind = "Boolean"; friendlyName = "bool"; return true;
            case SpecialType.System_String: kind = "String"; friendlyName = "string"; return true;
            case SpecialType.System_Single: kind = "Single"; friendlyName = "float"; return true;
            case SpecialType.System_Double: kind = "Double"; friendlyName = "double"; return true;
            case SpecialType.System_Int32: kind = "Int32"; friendlyName = "int"; return true;
            case SpecialType.System_UInt32: kind = "UInt32"; friendlyName = "uint"; return true;
            case SpecialType.System_Int64: kind = "Int64"; friendlyName = "long"; return true;
            case SpecialType.System_UInt64: kind = "UInt64"; friendlyName = "ulong"; return true;
            case SpecialType.System_Int16: kind = "Int16"; friendlyName = "short"; return true;
            case SpecialType.System_UInt16: kind = "UInt16"; friendlyName = "ushort"; return true;
            case SpecialType.System_Byte: kind = "Byte"; friendlyName = "byte"; return true;
            case SpecialType.System_SByte: kind = "SByte"; friendlyName = "sbyte"; return true;
            default: return false;
        }
    }

    private static void Generate(SourceProductionContext context, ImmutableArray<ComponentInfo> components)
    {
        if (components.IsDefaultOrEmpty) return;

        foreach (var info in components)
        {
            if (info.Error is null) continue;

            var arguments = new List<object> { info.Name };
            arguments.AddRange(info.Error.Arguments);
            var descriptor = info.Error.Code switch
            {
                "read-only" => UnwritableField,
                "unsupported-type" => UnsupportedFieldType,
                _ => UnsupportedShape
            };
            context.ReportDiagnostic(Diagnostic.Create(descriptor, info.Error.Location, arguments.ToArray()));
        }

        var usable = components.Where(c => c.Error is null).ToArray();
        if (usable.Length == 0) return;

        // Deterministic output: declaration order within the compilation.
        var duplicates = new HashSet<string>(
            usable.GroupBy(c => c.TypeName).Where(g => g.Count() > 1).Select(g => g.Key));

        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated/>");
        builder.AppendLine("// Generated by Niantu.CodeGen. Do not edit.");
        builder.AppendLine("#nullable enable");
        builder.AppendLine();
        builder.AppendLine("namespace Niantu.Generated");
        builder.AppendLine("{");

        foreach (var info in usable)
        {
            EmitCodec(builder, info, duplicates.Contains(info.TypeName));
        }

        builder.AppendLine("}");

        context.AddSource("Niantu.ComponentCodecs.g.cs", SourceText.From(builder.ToString(), Encoding.UTF8));
    }

    private static void EmitCodec(StringBuilder builder, ComponentInfo info, bool mangleName)
    {
        var codecName = mangleName
            ? info.Namespace.Replace(".", "_") + "_" + info.TypeName + "Codec"
            : info.TypeName + "Codec";
        var typeRef = info.TypeFullName;
        var visibility = info.IsPublic ? "public" : "internal";

        builder.AppendLine($"    /// <summary>Canonical codec for component \"{info.Name}\" ({typeRef}).</summary>");
        builder.AppendLine($"    {visibility} sealed class {codecName} : global::Niantu.Core.IComponentCodec<{typeRef}>");
        builder.AppendLine("    {");
        builder.AppendLine($"        public string Name => \"{Escape(info.Name)}\";");
        builder.AppendLine();
        builder.AppendLine("        private static readonly global::Niantu.Core.FieldSchema[] FieldSchemas =");
        builder.AppendLine("        {");
        foreach (var field in info.Fields)
        {
            var doc = field.Doc is null ? string.Empty : $", Doc = \"{Escape(field.Doc)}\"";
            builder.AppendLine(
                $"            new global::Niantu.Core.FieldSchema {{ Name = \"{Escape(field.Name)}\", Type = \"{Escape(field.FriendlyName)}\"{doc} }},");
        }
        builder.AppendLine("        };");
        builder.AppendLine();
        builder.AppendLine("        public global::System.Collections.Generic.IReadOnlyList<global::Niantu.Core.FieldSchema> Fields => FieldSchemas;");
        builder.AppendLine();

        builder.AppendLine($"        public void Write(global::System.Text.Json.Utf8JsonWriter writer, in {typeRef} value)");
        builder.AppendLine("        {");
        builder.AppendLine("            writer.WriteStartObject();");
        foreach (var field in info.Fields)
        {
            EmitWrite(builder, field);
        }
        builder.AppendLine("            writer.WriteEndObject();");
        builder.AppendLine("        }");
        builder.AppendLine();

        builder.AppendLine($"        public {typeRef} Read(global::System.Text.Json.JsonElement element)");
        builder.AppendLine("        {");
        builder.AppendLine($"            var value = new {typeRef}();");
        for (var i = 0; i < info.Fields.Count; i++)
        {
            var field = info.Fields[i];
            builder.AppendLine(
                $"            if (element.TryGetProperty(\"{Escape(field.Name)}\", out var p{i})) value.{field.Name} = {EmitRead($"p{i}", field)};");
        }
        builder.AppendLine("            return value;");
        builder.AppendLine("        }");
        builder.AppendLine();

        builder.AppendLine($"        public bool TryGetField(in {typeRef} value, string fieldName, out object? field)");
        builder.AppendLine("        {");
        builder.AppendLine("            switch (fieldName)");
        builder.AppendLine("            {");
        foreach (var field in info.Fields)
        {
            builder.AppendLine($"                case \"{Escape(field.Name)}\": field = value.{field.Name}; return true;");
        }
        builder.AppendLine("                default: field = null; return false;");
        builder.AppendLine("            }");
        builder.AppendLine("        }");
        builder.AppendLine("    }");
        builder.AppendLine();
    }

    private static void EmitWrite(StringBuilder builder, FieldInfo field)
    {
        var name = Escape(field.Name);
        switch (field.Kind)
        {
            case "String":
                builder.AppendLine($"            if (value.{field.Name} is null) writer.WriteNull(\"{name}\");");
                builder.AppendLine($"            else writer.WriteString(\"{name}\", value.{field.Name});");
                break;
            case "Boolean":
                builder.AppendLine($"            writer.WriteBoolean(\"{name}\", value.{field.Name});");
                break;
            default:
                builder.AppendLine($"            writer.WriteNumber(\"{name}\", value.{field.Name});");
                break;
        }
    }

    private static string EmitRead(string element, FieldInfo field) => field.Kind switch
    {
        "String" => $"{element}.GetString()!",
        "Boolean" => $"{element}.GetBoolean()",
        "Single" => $"{element}.GetSingle()",
        "Double" => $"{element}.GetDouble()",
        "Int32" => $"{element}.GetInt32()",
        "UInt32" => $"{element}.GetUInt32()",
        "Int64" => $"{element}.GetInt64()",
        "UInt64" => $"{element}.GetUInt64()",
        "Int16" => $"{element}.GetInt16()",
        "UInt16" => $"{element}.GetUInt16()",
        "Byte" => $"{element}.GetByte()",
        "SByte" => $"{element}.GetSByte()",
        _ => throw new InvalidOperationException($"unmapped field kind '{field.Kind}'")
    };

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>Summary text of the field's XML doc comment, if any. Reads the
    /// syntax trivia directly so it works regardless of the /doc build switch.</summary>
    private static string? DocComment(IFieldSymbol field)
    {
        var collected = new StringBuilder();
        foreach (var reference in field.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is not Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax declarator)
                continue;

            var node = declarator.Parent?.Parent ?? declarator;
            foreach (var trivia in node.GetLeadingTrivia())
            {
                if (!trivia.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.SingleLineCommentTrivia)) continue;
                var text = trivia.ToString();
                if (!text.StartsWith("///", StringComparison.Ordinal)) continue;
                collected.Append(text.Substring(3).Trim()).Append(' ');
            }
        }

        var joined = collected.ToString().Trim();
        if (joined.Length == 0) return null;

        var summaryStart = joined.IndexOf("<summary>", StringComparison.Ordinal);
        var summaryEnd = joined.IndexOf("</summary>", StringComparison.Ordinal);
        var inner = summaryStart >= 0 && summaryEnd > summaryStart
            ? joined.Substring(summaryStart + "<summary>".Length, summaryEnd - summaryStart - "<summary>".Length)
            : joined;
        var plain = System.Text.RegularExpressions.Regex.Replace(inner, "<[^>]+>", " ");
        plain = System.Text.RegularExpressions.Regex.Replace(plain, @"\s+", " ").Trim();
        return plain.Length == 0 ? null : plain;
    }

    private sealed record FieldInfo(string Name, string Kind, string FriendlyName, string? Doc);

    private sealed record FailureInfo(string Code, Location Location, IReadOnlyList<object> Arguments);

    private sealed record ComponentInfo(
        string Name,
        string TypeFullName,
        string TypeName,
        string Namespace,
        bool IsPublic,
        IReadOnlyList<FieldInfo> Fields,
        FailureInfo? Error)
    {
        public static ComponentInfo Failed(
            string typeName,
            string message,
            Location location,
            string? fieldName = null,
            string? fieldType = null)
        {
            var code = fieldType is not null
                ? "unsupported-type"
                : fieldName is not null ? "read-only" : "shape";
            IReadOnlyList<object> arguments = code switch
            {
                "unsupported-type" => new List<object> { fieldName!, fieldType! },
                "read-only" => new List<object> { fieldName! },
                _ => new List<object> { message }
            };
            return new ComponentInfo(
                typeName, string.Empty, typeName, string.Empty, true,
                Array.Empty<FieldInfo>(),
                new FailureInfo(code, location, arguments));
        }
    }
}
