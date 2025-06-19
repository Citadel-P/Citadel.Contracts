using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;


namespace SourceGen;

/// <summary>
/// Scans for types decorated with the <c>[RequirePermission]</c> attribute and generates a <c>PermissionMetadataProvider</c>
/// implementation that maps each type to its required permissions. This enables efficient, compile-time discovery of permission
/// requirements for request types, supporting authorization and metadata queries at runtime.
/// </summary>
/// /// <remarks>
/// This generator emits code only when building the Citadel.Application project.
/// </remarks>
[Generator]
public class PermissionRegistryGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var assemblyNameProvider = context.CompilationProvider
            .Select((compilation, _) => compilation.AssemblyName);

        var shouldGenerate = assemblyNameProvider
            .Select((name, _) => name == "Citadel.Application");

        var syntaxProvider = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => node is TypeDeclarationSyntax tds && tds.AttributeLists.Count > 0,
                transform: static (ctx, _) =>
                {
                    var typeDecl = (TypeDeclarationSyntax)ctx.Node;
                    return ctx.SemanticModel.GetDeclaredSymbol(typeDecl) as INamedTypeSymbol;
                })
            .Where(static symbol => symbol is not null);

        var combined = context.CompilationProvider.Combine(syntaxProvider.Collect());
        var filtered = shouldGenerate.Combine(combined);

        context.RegisterSourceOutput(filtered, (spc, input) =>
        {
            var (shouldGen, (compilation, symbols)) = input;

            if (!shouldGen)
                return;

            var requirePermissionAttr = compilation.GetTypeByMetadataName("Hosting.Common.Attributes.RequirePermissionAttribute");
            if (requirePermissionAttr is null)
                return;

            var permissionMappings = new List<(string TypeName, List<string> Permissions)>();

            foreach (var symbol in symbols)
            {
                var attributes = symbol!.GetAttributes()
                    .Where(attr => SymbolEqualityComparer.Default.Equals(attr.AttributeClass, requirePermissionAttr))
                    .ToList();

                if (attributes.Count == 0)
                    continue;

                var perms = attributes
                    .Select(attr => attr.ConstructorArguments[0].Value?.ToString() ?? string.Empty)
                    .ToList();

                var typeName = symbol.ToDisplayString(); // includes namespace
                permissionMappings.Add((typeName, perms));
            }

            var sb = new StringBuilder();
            sb.AppendLine("using System;");
            sb.AppendLine("using System.Collections.Generic;");
            sb.AppendLine("using Hosting.Common.Pipelines.Interfaces;");
            sb.AppendLine();
            sb.AppendLine("namespace Citadel.SourceGen");
            sb.AppendLine("{");
            sb.AppendLine("    internal sealed class PermissionMetadataProvider : IPermissionMetadataProvider");
            sb.AppendLine("    {");
            sb.AppendLine("        private static readonly Dictionary<Type, List<string>> _permissionsByType = new()");
            sb.AppendLine("        {");

            foreach (var (typeName, perms) in permissionMappings)
            {
                sb.AppendLine($"            [typeof({typeName})] = new List<string> {{ {string.Join(", ", perms.Select(p => $"\"{p}\""))} }},");
            }

            sb.AppendLine("        };");
            sb.AppendLine();
            sb.AppendLine("        public IReadOnlyList<string> GetPermissionsFor(Type type)");
            sb.AppendLine("        {");
            sb.AppendLine("            if (_permissionsByType.TryGetValue(type, out var perms))");
            sb.AppendLine("                return perms;");
            sb.AppendLine("            return [];");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");

            spc.AddSource("PermissionMetadataProvider.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
        });
    }
}
