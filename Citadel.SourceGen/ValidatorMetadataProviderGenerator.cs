using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using System.Collections.Immutable;
using System.Text;

namespace SourceGen;

/// <summary>
/// Generates metadata providers for validators and error factories. 
/// This generator scans for request types with nested <c>Validator</c> classes that inherit from FluentValidation.AbstractValidator<T>,
/// and for request types implementing IQuery<Result> or <c>ICommand<Result>. It emits:
///   * ValidatorMetadataProvider: Enables runtime resolution of validators for request types.
///   * ErrorFactoryProvider: Provides error result factories for request types, supporting consistent error handling.
/// </summary>
/// <remarks>
/// This generator emits code only when building the Citadel.Application & Citadel.Agent.Application projects.
/// </remarks>
[Generator]
public sealed class ValidatorMetadataProviderGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var assemblyNameProvider = context.CompilationProvider
            .Select((compilation, _) => compilation.AssemblyName);

        var shouldGenerate = assemblyNameProvider
            .Select((name, _) => name == "Citadel.Application" || name == "Citadel.Agent.Application");

        var validatorCandidates = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (s, _) => s is TypeDeclarationSyntax,
                transform: static (ctx, _) => (TypeDeclarationSyntax)ctx.Node)
            .Where(static node => node.Members.OfType<TypeDeclarationSyntax>()
                .Any(inner => inner.Identifier.Text == "Validator"));

        var requestCandidates = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (s, _) => s is ClassDeclarationSyntax or RecordDeclarationSyntax,
                transform: static (ctx, _) => (TypeDeclarationSyntax)ctx.Node)
            .Where(static node => node is not null);

        var validatorCombined = shouldGenerate.Combine(context.CompilationProvider.Combine(validatorCandidates.Collect()));
        var requestCombined = shouldGenerate.Combine(context.CompilationProvider.Combine(requestCandidates.Collect()));

        context.RegisterSourceOutput(validatorCombined, (spc, tuple) =>
        {
            var (shouldGen, (compilation, types)) = tuple;
            if (!shouldGen) return;
            GenerateValidatorMetadataProvider(spc, (compilation, types));
        });

        context.RegisterSourceOutput(requestCombined, (spc, tuple) =>
        {
            var (shouldGen, (compilation, types)) = tuple;
            if (!shouldGen) return;
            GenerateErrorFactoryRegistry(spc, (compilation, types));
        });
    }

    private void GenerateValidatorMetadataProvider(SourceProductionContext spc, (Compilation compilation, ImmutableArray<TypeDeclarationSyntax> types) source)
    {
        var (compilation, types) = source;

        var validatorBase = compilation.GetTypeByMetadataName("FluentValidation.AbstractValidator`1");
        if (validatorBase is null) return;

        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("using System.Collections.Generic;");
        builder.AppendLine("using FluentValidation;");
        builder.AppendLine("using Hosting.Common.Pipelines.Interfaces;");
        builder.AppendLine();
        builder.AppendLine("namespace Citadel.SourceGen;");
        builder.AppendLine();
        builder.AppendLine("internal sealed class ValidatorMetadataProvider : IValidatorMetadataProvider");
        builder.AppendLine("{");
        builder.AppendLine("    private static readonly Dictionary<Type, Func<IValidator>> _validators = new()");
        builder.AppendLine("    {");

        foreach (var syntax in types.Distinct())
        {
            var model = compilation.GetSemanticModel(syntax.SyntaxTree);
            var symbol = model.GetDeclaredSymbol(syntax) as INamedTypeSymbol;
            if (symbol is null)
                continue;

            var validator = symbol.GetTypeMembers("Validator").FirstOrDefault();
            if (validator is null)
                continue;

            if (!InheritsFrom(validator, validatorBase))
                continue;

            var requestType = symbol.ToDisplayString();
            builder.AppendLine($"        {{ typeof({requestType}), () => new {requestType}.Validator() }},");
        }

        builder.AppendLine("    };");
        builder.AppendLine();
        builder.AppendLine("    public IValidator? ResolveValidator(object request)");
        builder.AppendLine("    {");
        builder.AppendLine("        if (request is null) return null;");
        builder.AppendLine("        return _validators.TryGetValue(request.GetType(), out var factory)");
        builder.AppendLine("            ? factory() : null;");
        builder.AppendLine("    }");
        builder.AppendLine("}");

        spc.AddSource("ValidatorMetadataProvider.g.cs", SourceText.From(builder.ToString(), Encoding.UTF8));
    }

    private void GenerateErrorFactoryRegistry(SourceProductionContext spc, (Compilation compilation, ImmutableArray<TypeDeclarationSyntax> types) source)
    {
        var(compilation, types) = source;

        var resultType = compilation.GetTypeByMetadataName("LightResults.Result");
        var resultGeneric = compilation.GetTypeByMetadataName("LightResults.Result`1");

        var iQuery = compilation.GetTypeByMetadataName("Mediator.IQuery`1");
        var iCommand = compilation.GetTypeByMetadataName("Mediator.ICommand`1");

        if (resultType is null || resultGeneric is null || iQuery is null || iCommand is null)
            return;

        var entries = new List<string>();

        foreach (var syntax in types.Distinct())
        {
            var model = compilation.GetSemanticModel(syntax.SyntaxTree);
            var symbol = model.GetDeclaredSymbol(syntax) as INamedTypeSymbol;
            if (symbol is null) continue;

            foreach (var iface in symbol.AllInterfaces)
            {
                if (!SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, iQuery) &&
                    !SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, iCommand))
                    continue;

                var responseType = iface.TypeArguments[0];

                if (SymbolEqualityComparer.Default.Equals(responseType, resultType))
                {
                    entries.Add($"        {{ typeof({symbol.ToDisplayString()}), error => Result.Failure(error) }},");
                }
                else if (responseType is INamedTypeSymbol named &&
                         SymbolEqualityComparer.Default.Equals(named.ConstructedFrom, resultGeneric))
                {
                    var innerType = named.TypeArguments[0].ToDisplayString();
                    entries.Add($"        {{ typeof({symbol.ToDisplayString()}), error => Result.Failure<{innerType}>(error) }},");
                }
            }
        }

        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("using System.Collections.Generic;");
        builder.AppendLine("using LightResults;");
        builder.AppendLine("using Hosting.Common.Pipelines.Interfaces;");
        builder.AppendLine();
        builder.AppendLine("namespace Citadel.SourceGen;");
        builder.AppendLine();
        builder.AppendLine("internal sealed class ErrorFactoryProvider : IErrorFactoryProvider");
        builder.AppendLine("{");
        builder.AppendLine("    private static readonly Dictionary<Type, Func<IError, object>> _factories = new()");
        builder.AppendLine("    {");

        foreach (var line in entries)
            builder.AppendLine(line);

        builder.AppendLine("    };");
        builder.AppendLine();
        builder.AppendLine("    public object CreateErrorResult(Type requestType, IError error)");
        builder.AppendLine("    {");
        builder.AppendLine("        if (_factories.TryGetValue(requestType, out var factory))");
        builder.AppendLine("            return factory(error);");
        builder.AppendLine();
        builder.AppendLine("        throw new InvalidOperationException($\"Unknown request type: {requestType.FullName}\");");
        builder.AppendLine("    }");
        builder.AppendLine("}");

        spc.AddSource("ErrorFactoryProvider.g.cs", SourceText.From(builder.ToString(), Encoding.UTF8));
    }

    private static bool InheritsFrom(INamedTypeSymbol? symbol, ISymbol? targetBaseType)
    {
        if (targetBaseType is null) return false;

        var current = symbol;
        while (current is not null)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, targetBaseType))
            {
                return true;
            }
            current = current.BaseType;
        }
        return false;
    }
}
