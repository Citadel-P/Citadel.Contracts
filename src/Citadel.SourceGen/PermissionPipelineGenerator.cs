using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace SourceGen;

[Generator]
public sealed class PermissionPipelineGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var candidates = context.SyntaxProvider.CreateSyntaxProvider(
            predicate: static (node, _) =>
                node is TypeDeclarationSyntax tds && tds.AttributeLists.Count > 0,
            transform: static (ctx, _) =>
            {
                var typeDecl = (TypeDeclarationSyntax)ctx.Node;
                return ctx.SemanticModel.GetDeclaredSymbol(typeDecl);
            })
            .Where(static s => s is not null);

        var assemblyNameProvider = context.CompilationProvider
            .Select((compilation, _) => compilation.AssemblyName);

        var shouldGenerate = assemblyNameProvider
            .Select((name, _) => name == "Citadel.Application");

        var combined = shouldGenerate.Combine(context.CompilationProvider.Combine(candidates.Collect()));

        context.RegisterSourceOutput(combined, (spc, input) =>
        {
            var (shouldGen, (compilation, symbols)) = input;

            if (!shouldGen)
                return;

            var attrSymbol = compilation.GetTypeByMetadataName(
                "Hosting.Common.Attributes.RequirePermissionAttribute");

            if (attrSymbol is null)
                return;

            var models = new List<Model>();

            foreach (var symbol in symbols.Distinct(SymbolEqualityComparer.Default))
            {
                if (symbol is not INamedTypeSymbol type)
                    continue;

                var attrs = type.GetAttributes()
                    .Where(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attrSymbol))
                    .ToList();

                if (attrs.Count == 0)
                    continue;

                var requirements = new List<Requirement>();

                foreach (var attr in attrs)
                {
                    var resourceType = GetEnumMemberName(attr.ConstructorArguments[0]);
                    var permissionLevel = GetEnumMemberName(attr.ConstructorArguments[1]);
                    var specificPermission = attr.ConstructorArguments.Length > 2
                        ? GetEnumMemberName(attr.ConstructorArguments[2])
                        : "None";

                    requirements.Add(new Requirement(resourceType!, permissionLevel!, specificPermission!));
                }

                var resourceIdProp = type.GetMembers()
                    .OfType<IPropertySymbol>();

                IPropertySymbol? singleIdProp = resourceIdProp
                    .FirstOrDefault(p => (p.Name == "Id" || p.Name == "PlatformId") && p.Type.ToDisplayString() == "System.Guid");

                IPropertySymbol? collectionProp = resourceIdProp
                    .FirstOrDefault(p => (p.Name == "Ids" || p.Name == "PlatformIds") && IsGuidCollection(p.Type));

                var resourceIdProperty = singleIdProp ?? collectionProp;

                models.Add(new Model(
                    type.ToDisplayString(),
                    requirements,
                    resourceIdProperty?.Name,
                    collectionProp is not null));
            }

            Generate(spc, models);
        });
    }

    private static void Generate(SourceProductionContext spc, List<Model> models)
    {
        var sb = new StringBuilder();

        sb.AppendLine("using System;");
        sb.AppendLine("using System.Linq;");
        sb.AppendLine("using System.Threading;");
        sb.AppendLine("using System.Threading.Tasks;");
        sb.AppendLine("using Hosting.Common;");
        sb.AppendLine("using Hosting.Common.Attributes;");
        sb.AppendLine("using Hosting.Common.ErrorTypes;");
        sb.AppendLine("using Hosting.Common.Pipelines.Interfaces;");
        sb.AppendLine("using LightResults;");
        sb.AppendLine();

        sb.AppendLine("namespace Citadel.SourceGen;");
        sb.AppendLine();

        sb.AppendLine("internal static class PermissionPipeline");
        sb.AppendLine("{");

        sb.AppendLine(@"    public static async Task<Result> Enforce<TRequest>(
        TRequest request,
        Guid userId,
        IPermissionService permissionService,
        CancellationToken ct)
    {");

            foreach (var m in models)
            {
                sb.AppendLine($"        if (request is {m.TypeName})");
                sb.AppendLine("        {");
                sb.AppendLine($"            var typedRequest = ({m.TypeName})(object)request!;");

                    if (m.ResourceIdPropertyName is not null)
                {
                    if (m.IsCollection)
                    {
                        // collections are represented as Guid[] at runtime; ensure we have a Guid[] instance
                        sb.AppendLine($"            var resourceIds = typedRequest.{m.ResourceIdPropertyName} is System.Guid[] idsArr ? idsArr : (typedRequest.{m.ResourceIdPropertyName} ?? System.Array.Empty<Guid>()).ToArray();");
                    }
                    else
                    {
                        sb.AppendLine($"            var resourceId = typedRequest.{m.ResourceIdPropertyName};");
                    }
                }
                else
                {
                    sb.AppendLine("            Guid? resourceId = null;");
                }

                foreach (var req in m.Requirements)
                {
                    var failureMessage = req.SpecificPermission == "None"
                        ? $"Missing permission [{req.PermissionLevel}] on [{req.ResourceType}]"
                        : $"Missing permission [{req.PermissionLevel}] with specific [{req.SpecificPermission}] on [{req.ResourceType}]";

                    if (m.ResourceIdPropertyName is not null && m.IsCollection)
                    {
                        sb.AppendLine($@"
            if (resourceIds.Length == 0) {{ return Result.Success(); }}
            var metadataMap = await permissionService.ResolvePermissionsAsyncForIds(userId, ResourceType.{req.ResourceType}, resourceIds, ct);
            foreach (var rid in resourceIds)
            {{
                if (!metadataMap.TryGetValue(rid, out var metadata) || !metadata.Has(PermissionLevel.{req.PermissionLevel}, SpecificPermission.{req.SpecificPermission}))
                {{
                    return Result.Failure(new ForbiddenError(""{failureMessage}""));
                }}
            }}");
                    }
                    else
                    {
                        sb.AppendLine($@"
            var metadata = await permissionService.ResolvePermissionsAsync(userId, ResourceType.{req.ResourceType}, resourceId, ct);
            if (!metadata.Has(PermissionLevel.{req.PermissionLevel}, SpecificPermission.{req.SpecificPermission}))
            {{
                return Result.Failure(new ForbiddenError(""{failureMessage}""));
            }}");
                    }
                }

                sb.AppendLine("            return Result.Success();");
                sb.AppendLine("        }");
            }

        sb.AppendLine("        return Result.Success();");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        spc.AddSource(
            "PermissionPipeline.g.cs",
            SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private static string GetEnumMemberName(TypedConstant argument)
    {
        if (argument.Type is not INamedTypeSymbol enumType || enumType.TypeKind != TypeKind.Enum || argument.Value is null)
            return argument.Value?.ToString() ?? string.Empty;

        var enumValue = Convert.ToUInt64(argument.Value);

        foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>())
        {
            if (!member.HasConstantValue || member.ConstantValue is null)
                continue;

            if (Convert.ToUInt64(member.ConstantValue) == enumValue)
                return member.Name;
        }

        return argument.Value.ToString()!;
    }

    private static bool IsGuidCollection(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol arrayType)
        {
            return arrayType.ElementType.ToDisplayString() == "System.Guid";
        }

        if (type is INamedTypeSymbol namedType)
        {
            if (namedType.ToDisplayString() == "System.Collections.Generic.IEnumerable<System.Guid>")
                return true;

            foreach (var iface in namedType.AllInterfaces)
            {
                if (iface.ToDisplayString() == "System.Collections.Generic.IEnumerable<System.Guid>")
                    return true;
            }
        }

        return false;
    }

    private sealed class Model(string typeName, List<PermissionPipelineGenerator.Requirement> requirements, string? resourceIdPropertyName, bool isCollection)
    {
        public string TypeName { get; } = typeName;
        public List<Requirement> Requirements { get; } = requirements;
        public string? ResourceIdPropertyName { get; } = resourceIdPropertyName;
        public bool IsCollection { get; } = isCollection;
    }

    private sealed class Requirement(string resourceType, string permissionLevel, string specificPermission)
    {
        public string ResourceType { get; } = resourceType;
        public string PermissionLevel { get; } = permissionLevel;
        public string SpecificPermission { get; } = specificPermission;
    }
}