using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace SourceGen;

/// <summary>
/// Automatically creates custom JSON converters for enum types (including nullable enums) used in properties and record constructor 
/// parameters. These converters ensure that only valid enum values are accepted during deserialization, throwing a specific exception
/// for invalid values, and provide a static method to register all generated converters with JsonSerializerOption
/// </summary>
/// <remarks>
/// This generator emits code only when building the Citadel.WebApi project.
/// </remarks>
[Generator]
public sealed class SafeEnumConverterGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var assemblyNameProvider = context.CompilationProvider
            .Select((compilation, _) => compilation.AssemblyName);

        var shouldGenerate = assemblyNameProvider
            .Select((name, _) => name == "Citadel.WebApi");

        var enumProperties = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (s, _) => s is PropertyDeclarationSyntax,
                transform: static (ctx, ct) => GetEnumPropertySymbol(ctx))
            .Where(static s => s is not null)
            .Select(static (s, _) => s!);

        var recordCtorParams = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (s, _) => s is RecordDeclarationSyntax rds && rds.ParameterList is not null,
                transform: static (ctx, ct) => GetEnumCtorParameterSymbols(ctx))
            .Where(static s => s is not null)
            .SelectMany(static (s, _) => s!);

        var allEnumSymbols = enumProperties.Collect().Combine(recordCtorParams.Collect());

        context.RegisterSourceOutput(
            shouldGenerate.Combine(allEnumSymbols),
            (spc, tuple) =>
            {
                var (shouldGen, (enumProps, ctorParams)) = tuple;

                if (!shouldGen)
                    return;

                var allTypes = enumProps
                    .Select(p => p.Type)
                    .Concat(ctorParams.Select(p => p.Type));

                ImmutableHashSet<INamedTypeSymbol> enums = allTypes
                    .OfType<INamedTypeSymbol>()
                    .ToImmutableHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);

                GenerateConverters(spc, enums);
            });
    }

    private void GenerateConverters(SourceProductionContext spc, ImmutableHashSet<INamedTypeSymbol> enums)
    {
        var seen = new HashSet<string>();
        var converters = new StringBuilder();
        var registerCalls = new StringBuilder();

        foreach (var type in enums.OrderBy(e => e.Name))
        {
            if (type is INamedTypeSymbol namedType)
            {
                var enumType = type;
                var isNullable = false;

                if (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                    type.TypeArguments.FirstOrDefault() is INamedTypeSymbol underlying &&
                    underlying.TypeKind == TypeKind.Enum)
                {
                    enumType = underlying;
                    isNullable = true;
                }

                if (enumType.TypeKind != TypeKind.Enum)
                    continue;

                var typeName = enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var name = enumType.Name;
                var converterSuffix = GetConverterSuffix(enumType);
                var key = typeName;

                if (!seen.Add(key))
                    continue;

                // Non-nullable converter
                converters.AppendLine("namespace Citadel.GeneratedConverters");
                converters.AppendLine("{");
                converters.AppendLine($"    public sealed class Safe{converterSuffix}Converter : System.Text.Json.Serialization.JsonConverter<{typeName}>");
                converters.AppendLine("    {");
                converters.AppendLine($"        public override {typeName} Read(ref System.Text.Json.Utf8JsonReader reader, System.Type typeToConvert, System.Text.Json.JsonSerializerOptions options)");
                converters.AppendLine("        {");
                converters.AppendLine("            var strValue = reader.GetString();");
                converters.AppendLine("            return strValue switch");
                converters.AppendLine("            {");

                foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue))
                {
                    converters.AppendLine($"                \"{member.Name}\" => {typeName}.{member.Name},");
                }

                converters.AppendLine($"                _ => throw new Hosting.Common.Exceptions.InvalidEnumValueException($\"Invalid value '{{strValue}}' for enum type '{name}'\")");
                converters.AppendLine("            };\n        }");
                converters.AppendLine();
                converters.AppendLine($"        public override void Write(System.Text.Json.Utf8JsonWriter writer, {typeName} value, System.Text.Json.JsonSerializerOptions options)");
                converters.AppendLine("            => writer.WriteStringValue(value.ToString());");
                converters.AppendLine("    }");
                converters.AppendLine("}");

                // Nullable converter
                converters.AppendLine("namespace Citadel.GeneratedConverters");
                converters.AppendLine("{");
                converters.AppendLine($"    public sealed class SafeNullable{converterSuffix}Converter : System.Text.Json.Serialization.JsonConverter<{typeName}?>");
                converters.AppendLine("    {");
                converters.AppendLine($"        public override {typeName}? Read(ref System.Text.Json.Utf8JsonReader reader, System.Type typeToConvert, System.Text.Json.JsonSerializerOptions options)");
                converters.AppendLine("        {");
                converters.AppendLine("            if (reader.TokenType == System.Text.Json.JsonTokenType.Null)");
                converters.AppendLine("                return null;");
                converters.AppendLine("            var strValue = reader.GetString();");
                converters.AppendLine("            return strValue switch");
                converters.AppendLine("            {");

                foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue))
                {
                    converters.AppendLine($"                \"{member.Name}\" => {typeName}.{member.Name},");
                }

                converters.AppendLine($"                _ => throw new Hosting.Common.Exceptions.InvalidEnumValueException($\"Invalid value '{{strValue}}' for enum type '{name}'\")");
                converters.AppendLine("            };\n        }");
                converters.AppendLine();
                converters.AppendLine($"        public override void Write(System.Text.Json.Utf8JsonWriter writer, {typeName}? value, System.Text.Json.JsonSerializerOptions options)");
                converters.AppendLine("        {");
                converters.AppendLine("            if (value is null)");
                converters.AppendLine("                writer.WriteNullValue();");
                converters.AppendLine("            else");
                converters.AppendLine("                writer.WriteStringValue(value.Value.ToString());");
                converters.AppendLine("        }");
                converters.AppendLine("    }");
                converters.AppendLine("}");

                registerCalls.AppendLine($"options.Converters.Add(new Citadel.GeneratedConverters.Safe{converterSuffix}Converter());");
                registerCalls.AppendLine($"options.Converters.Add(new Citadel.GeneratedConverters.SafeNullable{converterSuffix}Converter());");
            }
        }
        var registerSource = new StringBuilder();
        registerSource.AppendLine("// <auto-generated/>");
        registerSource.AppendLine("using System.Text.Json;");
        registerSource.AppendLine();
        registerSource.AppendLine("namespace Citadel.GeneratedConverters");
        registerSource.AppendLine("{");
        registerSource.AppendLine("    public static class SafeEnumConverters");
        registerSource.AppendLine("    {");
        registerSource.AppendLine("        public static void Register(JsonSerializerOptions options)");
        registerSource.AppendLine("        {");
        registerSource.Append(registerCalls.ToString());
        registerSource.AppendLine("        }");
        registerSource.AppendLine("    }");
        registerSource.AppendLine("}");

        spc.AddSource("SafeEnumConverters.g.cs", registerSource.ToString());
        spc.AddSource("SafeEnumImplementations.g.cs", converters.ToString());
    }

    private static string GetConverterSuffix(INamedTypeSymbol enumType)
    {
        var name = enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
            .Replace("global::", string.Empty);
        var builder = new StringBuilder(name.Length);

        foreach (var ch in name)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_')
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static IPropertySymbol? GetEnumPropertySymbol(GeneratorSyntaxContext context)
    {
        if (context.Node is not PropertyDeclarationSyntax propSyntax)
            return null;

        var symbol = context.SemanticModel.GetDeclaredSymbol(propSyntax);
        if (symbol is not IPropertySymbol propSymbol)
            return null;

        return propSymbol.Type is INamedTypeSymbol nts &&
               (nts.TypeKind == TypeKind.Enum ||
                (nts.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                 nts.TypeArguments.FirstOrDefault()?.TypeKind == TypeKind.Enum))
            ? propSymbol
            : null;
    }

    private static IEnumerable<IParameterSymbol>? GetEnumCtorParameterSymbols(GeneratorSyntaxContext context)
    {
        if (context.Node is not RecordDeclarationSyntax rds || rds.ParameterList == null)
            return null;

        var model = context.SemanticModel;
        var symbol = model.GetDeclaredSymbol(rds) as INamedTypeSymbol;
        if (symbol is null)
            return null;

        var ctor = symbol.InstanceConstructors.FirstOrDefault(c => c.Parameters.Length == rds.ParameterList.Parameters.Count);
        if (ctor is null)
            return null;

        return ctor.Parameters.Where(p =>
            p.Type is INamedTypeSymbol nts &&
            (nts.TypeKind == TypeKind.Enum ||
             (nts.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
              nts.TypeArguments.FirstOrDefault()?.TypeKind == TypeKind.Enum)));
    }
}
