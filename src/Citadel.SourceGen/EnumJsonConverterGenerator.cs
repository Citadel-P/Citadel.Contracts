using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SourceGen;

/// <summary>
/// Discovers all public enums defined in the <c>Citadel.Application</c> and <c>Citadel.Domain</c> projects, and
/// generates strongly typed <see cref="System.Text.Json.Serialization.JsonStringEnumConverter{TEnum}"/> instances for them.
/// This allows enums to be serialized as strings in AOT scenarios without having to decorate each enum with <c>[JsonConverter]</c> attributes or register
/// </summary>
/// /// <remarks>
/// This generator emits code only when building the Citadel.Application project.
/// </remarks>
[Generator]
public sealed class EnumJsonConverterGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var assemblyNameProvider = context.CompilationProvider
            .Select((compilation, _) => compilation.AssemblyName);

        var shouldGenerate = assemblyNameProvider
            .Select((name, _) => name == "Citadel.Application");

        // Incremental provider for Compilation
        var compilationProvider = context.CompilationProvider;

        var filtered = shouldGenerate.Combine(compilationProvider);

        context.RegisterSourceOutput(filtered, (spc, input) =>
        {
            var (shouldGen, compilation) = input;

            if (!shouldGen)
                return;

            var enums = new List<INamedTypeSymbol>();

            // Source enums in WebApi
            CollectEnums(compilation.GlobalNamespace, enums);

            // Public enums in referenced assemblies
            foreach (var reference in compilation.References)
            {
                if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol asm)
                    CollectEnums(asm.GlobalNamespace, enums);
            }

            // Filter only Application and Domain namespaces
            var filtered = enums
                .Where(e =>
                {
                    var ns = e.ContainingNamespace.ToDisplayString();
                    return ns.StartsWith("Application") || ns.StartsWith("Domain");
                })
                .Distinct(SymbolEqualityComparer.Default)
                .Cast<INamedTypeSymbol>()
                .ToArray();

            if (filtered.Length == 0)
                return; // nothing to generate

            // Generate converter source
            var source = GenerateConverters(filtered);
            spc.AddSource("GeneratedJsonConverters.g.cs", source);
        });
    }

    private static void CollectEnums(INamespaceSymbol ns, List<INamedTypeSymbol> list)
    {
        foreach (var type in ns.GetTypeMembers())
        {
            if (type.TypeKind == TypeKind.Enum && type.DeclaredAccessibility == Accessibility.Public)
                list.Add(type);

            foreach (var nested in GetNestedPublicEnums(type))
                list.Add(nested);
        }

        foreach (var subNs in ns.GetNamespaceMembers())
            CollectEnums(subNs, list);
    }

    private static IEnumerable<INamedTypeSymbol> GetNestedPublicEnums(INamedTypeSymbol type)
    {
        foreach (var nested in type.GetTypeMembers())
        {
            if (nested.TypeKind == TypeKind.Enum && nested.DeclaredAccessibility == Accessibility.Public)
                yield return nested;

            foreach (var deeper in GetNestedPublicEnums(nested))
                yield return deeper;
        }
    }

    private static string GenerateConverters(INamedTypeSymbol[] enums)
    {
        var sb = new StringBuilder();
        sb.AppendLine("using System.Text.Json.Serialization;");
        sb.AppendLine();
        sb.AppendLine("namespace Citadel.SourceGen");
        sb.AppendLine("{");
        sb.AppendLine("    public static partial class GeneratedJsonConverters");
        sb.AppendLine("    {");
        sb.AppendLine("        public static readonly JsonConverter[] All = new JsonConverter[]");
        sb.AppendLine("        {");

        foreach (var e in enums)
        {
            sb.AppendLine($"            new JsonStringEnumConverter<{e.ToDisplayString()}>(),");
        }

        sb.AppendLine("        };");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }
}
