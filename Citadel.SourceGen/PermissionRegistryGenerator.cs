using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;


namespace SourceGen;

[Generator]
public class PermissionRegistryGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var syntaxProvider = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => node is TypeDeclarationSyntax tds && tds.AttributeLists.Count > 0,
                transform: static (ctx, _) =>
                {
                    var typeDecl = (TypeDeclarationSyntax)ctx.Node;
                    var symbol = ctx.SemanticModel.GetDeclaredSymbol(typeDecl) as INamedTypeSymbol;
                    return symbol;
                })
            .Where(static symbol => symbol is not null);

        var compilationAndSymbols = context.CompilationProvider.Combine(syntaxProvider.Collect());

        context.RegisterSourceOutput(compilationAndSymbols, (spc, source) =>
        {
            var (compilation, symbols) = source;
            var requirePermissionAttr = compilation.GetTypeByMetadataName("Hosting.Common.Attributes.RequirePermissionAttribute");

            if (requirePermissionAttr is null)
                return;

            var permissionMappings = new List<(string TypeName, List<string> Permissions)>();

            foreach (var symbol in symbols)
            {
                if (symbol is null)
                    continue;

                var attributes = symbol.GetAttributes()
                    .Where(attr => SymbolEqualityComparer.Default.Equals(attr.AttributeClass, requirePermissionAttr))
                    .ToList();

                if (attributes is null || attributes.Count == 0)
                    continue;

                var perms = attributes.Select(attr =>
                {
                    var full = attr.ConstructorArguments[0].Value?.ToString();
                    return full ?? string.Empty;
                }).ToList();

                var typeName = symbol.ToDisplayString(); // this includes namespace
                permissionMappings.Add((typeName, perms));
            }

            var sb = new StringBuilder();
            sb.AppendLine("using System;");
            sb.AppendLine("using System.Collections.Generic;");
            sb.AppendLine();
            sb.AppendLine("namespace Citadel.SourceGen");
            sb.AppendLine("{");
            sb.AppendLine("    public static class PermissionMetadataRegistry");
            sb.AppendLine("    {");
            sb.AppendLine("        public static readonly Dictionary<Type, List<string>> PermissionsByType = new()");
            sb.AppendLine("        {");

            foreach (var (typeName, perms) in permissionMappings)
            {
                sb.AppendLine($"            [typeof({typeName})] = new List<string> {{ {string.Join(", ", perms.Select(p => $"\"{p}\""))} }},");
            }

            sb.AppendLine("        };\n    }\n}");

            spc.AddSource("PermissionMetadataRegistry.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
        });

    }
}
