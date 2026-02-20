using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text;

namespace SourceGen;

[Generator]
public sealed class AlertEvaluatorRegistryGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var isTargetAssembly = context.CompilationProvider
            .Select(static (compilation, _) => compilation.AssemblyName == "Citadel.Application");

        var evaluators = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, _) =>
                {
                    var symbol = ctx.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)ctx.Node);
                    if (symbol is null)
                        return null;

                    foreach (var attr in symbol.GetAttributes())
                    {
                        if (attr.AttributeClass?.ToDisplayString() ==
                            "Application.Services.Alerts.AlertEvaluatorAttribute")
                        {
                            return symbol;
                        }
                    }

                    return null;
                })
            .Where(static s => s is not null)!;

        // Combine assembly filter + evaluator discovery
        var filtered = isTargetAssembly.Combine(evaluators.Collect());

        context.RegisterSourceOutput(filtered, static (spc, input) =>
        {
            var (shouldGenerate, symbols) = input;

            if (!shouldGenerate || symbols.Length == 0)
                return;

            var sb = new StringBuilder();
            sb.AppendLine("using Microsoft.Extensions.DependencyInjection;");
            sb.AppendLine("using Application.Services.Alerts;");
            sb.AppendLine();
            sb.AppendLine("namespace Application.Services");
            sb.AppendLine("{");
            sb.AppendLine("    public static class AlertEvaluatorRegistryExtension");
            sb.AppendLine("    {");
            sb.AppendLine("        public static IServiceCollection AddAlertEvaluators(this IServiceCollection services)");
            sb.AppendLine("        {");

            foreach (var symbol in symbols)
            {
                var attr = symbol.GetAttributes()
                    .First(a => a.AttributeClass!.ToDisplayString() ==
                        "Application.Services.Alerts.AlertEvaluatorAttribute");

                var fullName = symbol.ToDisplayString();

                sb.AppendLine(
                    $"            services.AddSingleton<IAlertEvaluator, {fullName}>();");
            }
            sb.AppendLine("            return services;");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");

            spc.AddSource("AlertEvaluatorRegistry.g.cs", sb.ToString());
        });
    }
}
