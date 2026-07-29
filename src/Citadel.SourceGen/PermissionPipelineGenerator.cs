using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

#pragma warning disable RS2008

namespace SourceGen;

[Generator]
public sealed class PermissionPipelineGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor MissingResourceIdProperty = new(
        id: "CITADEL001",
        title: "Permission resource ID property was not found",
        messageFormat: "Request '{0}' declares permission resource ID property '{1}', but that property does not exist",
        category: "Citadel.Permissions",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor InvalidResourceIdProperty = new(
        id: "CITADEL002",
        title: "Permission resource ID property has an unsupported type",
        messageFormat: "Permission resource ID property '{0}.{1}' must be Guid, Guid?, or a collection of Guid",
        category: "Citadel.Permissions",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

#pragma warning restore RS2008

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
                var properties = type.GetMembers().OfType<IPropertySymbol>().ToList();

                foreach (var attr in attrs)
                {
                    var resourceType = GetEnumMemberName(attr.ConstructorArguments[0]);
                    var permissionLevel = GetEnumMemberName(attr.ConstructorArguments[1]);
                    var specificPermission = attr.ConstructorArguments.Length > 2
                        ? GetEnumMemberName(attr.ConstructorArguments[2])
                        : "None";

                    var explicitPropertyName = attr.NamedArguments
                        .FirstOrDefault(pair => pair.Key == "ResourceIdProperty")
                        .Value.Value as string;

                    var resourceIdProperty = ResolveResourceIdProperty(
                        type,
                        properties,
                        resourceType!,
                        explicitPropertyName,
                        attr,
                        spc);

                    requirements.Add(new Requirement(
                        resourceType!,
                        permissionLevel!,
                        specificPermission!,
                        resourceIdProperty?.Name,
                        resourceIdProperty?.Kind ?? ResourceIdKind.None));
                }

                models.Add(new Model(type.ToDisplayString(), requirements));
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

                for (var requirementIndex = 0; requirementIndex < m.Requirements.Count; requirementIndex++)
                {
                    var req = m.Requirements[requirementIndex];
                    var failureMessage = req.SpecificPermission == "None"
                        ? $"Missing permission [{req.PermissionLevel}] on [{req.ResourceType}]"
                        : $"Missing permission [{req.PermissionLevel}] with specific [{req.SpecificPermission}] on [{req.ResourceType}]";

                    if (req.ResourceIdKind == ResourceIdKind.Collection)
                    {
                        sb.AppendLine($@"
            var resourceIds{requirementIndex} = typedRequest.{req.ResourceIdPropertyName}?.ToArray() ?? System.Array.Empty<Guid>();
            if (resourceIds{requirementIndex}.Length == 0)
            {{
                var globalMetadata{requirementIndex} = await permissionService.ResolvePermissionsAsync(userId, ResourceType.{req.ResourceType}, null, ct);
                if (!globalMetadata{requirementIndex}.Has(PermissionLevel.{req.PermissionLevel}, SpecificPermission.{req.SpecificPermission}))
                {{
                    return Result.Failure(new ForbiddenError(""{failureMessage}""));
                }}
            }}
            else
            {{
                var metadataMap{requirementIndex} = await permissionService.ResolvePermissionsAsyncForIds(userId, ResourceType.{req.ResourceType}, resourceIds{requirementIndex}, ct);
                foreach (var resourceId{requirementIndex} in resourceIds{requirementIndex})
                {{
                    if (!metadataMap{requirementIndex}.TryGetValue(resourceId{requirementIndex}, out var metadata{requirementIndex}) || !metadata{requirementIndex}.Has(PermissionLevel.{req.PermissionLevel}, SpecificPermission.{req.SpecificPermission}))
                    {{
                        return Result.Failure(new ForbiddenError(""{failureMessage}""));
                    }}
                }}
            }}");
                    }
                    else
                    {
                        var resourceIdExpression = req.ResourceIdKind == ResourceIdKind.None
                            ? "null"
                            : $"typedRequest.{req.ResourceIdPropertyName}";

                        sb.AppendLine($@"
            var metadata{requirementIndex} = await permissionService.ResolvePermissionsAsync(userId, ResourceType.{req.ResourceType}, {resourceIdExpression}, ct);
            if (!metadata{requirementIndex}.Has(PermissionLevel.{req.PermissionLevel}, SpecificPermission.{req.SpecificPermission}))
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

    private static ResourceIdProperty? ResolveResourceIdProperty(
        INamedTypeSymbol requestType,
        IReadOnlyCollection<IPropertySymbol> properties,
        string resourceType,
        string? explicitPropertyName,
        AttributeData attribute,
        SourceProductionContext context)
    {
        IPropertySymbol? property;

        if (!string.IsNullOrWhiteSpace(explicitPropertyName))
        {
            property = properties.FirstOrDefault(candidate => candidate.Name == explicitPropertyName);
            if (property is null)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    MissingResourceIdProperty,
                    attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(),
                    requestType.ToDisplayString(),
                    explicitPropertyName));
                return null;
            }
        }
        else
        {
            property = properties.FirstOrDefault(candidate => candidate.Name == "Id" && IsGuid(candidate.Type))
                ?? properties.FirstOrDefault(candidate => candidate.Name == "Ids" && IsGuidCollection(candidate.Type));

            if (property is null && resourceType == "Platform")
            {
                property = properties.FirstOrDefault(candidate => candidate.Name == "PlatformId" && IsGuid(candidate.Type))
                    ?? properties.FirstOrDefault(candidate => candidate.Name == "PlatformIds" && IsGuidCollection(candidate.Type));
            }

            if (property is null)
                return null;
        }

        var kind = GetResourceIdKind(property.Type);
        if (kind == ResourceIdKind.None)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                InvalidResourceIdProperty,
                attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(),
                requestType.ToDisplayString(),
                property.Name));
            return null;
        }

        return new ResourceIdProperty(property.Name, kind);
    }

    private static ResourceIdKind GetResourceIdKind(ITypeSymbol type)
    {
        if (IsGuid(type))
            return ResourceIdKind.Single;

        if (type is INamedTypeSymbol namedType
            && namedType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            && namedType.TypeArguments.Length == 1
            && IsGuid(namedType.TypeArguments[0]))
        {
            return ResourceIdKind.Nullable;
        }

        return IsGuidCollection(type) ? ResourceIdKind.Collection : ResourceIdKind.None;
    }

    private static bool IsGuid(ITypeSymbol type)
        => type.ToDisplayString() == "System.Guid";

    private sealed class Model(string typeName, List<PermissionPipelineGenerator.Requirement> requirements)
    {
        public string TypeName { get; } = typeName;
        public List<Requirement> Requirements { get; } = requirements;
    }

    private sealed class Requirement(
        string resourceType,
        string permissionLevel,
        string specificPermission,
        string? resourceIdPropertyName,
        ResourceIdKind resourceIdKind)
    {
        public string ResourceType { get; } = resourceType;
        public string PermissionLevel { get; } = permissionLevel;
        public string SpecificPermission { get; } = specificPermission;
        public string? ResourceIdPropertyName { get; } = resourceIdPropertyName;
        public ResourceIdKind ResourceIdKind { get; } = resourceIdKind;
    }

    private sealed class ResourceIdProperty(string name, ResourceIdKind kind)
    {
        public string Name { get; } = name;
        public ResourceIdKind Kind { get; } = kind;
    }

    private enum ResourceIdKind
    {
        None,
        Single,
        Nullable,
        Collection
    }
}
