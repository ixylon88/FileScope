using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace FileScope.Analyzers;

/// <summary>Checks the references passed to the compiler for each target, including transitive references.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class LayerAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Dependency = new(
        "FSARCH002", "Keep production layers independent",
        "Remove the dependency from '{0}' to '{1}' and share data through FileScope.Contracts",
        "Architecture", DiagnosticSeverity.Warning, isEnabledByDefault: true, customTags: [WellKnownDiagnosticTags.CompilationEnd]);

    private static readonly DiagnosticDescriptor ContractBody = new(
        "FSARCH003", "Keep implementations out of contracts",
        "Move the implementation of '{0}' out of FileScope.Contracts",
        "Architecture", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor Desktop = new(
        "FSARCH005", "Keep WPF out of portable layers",
        "Remove the WPF reference '{0}' from '{1}'",
        "Architecture", DiagnosticSeverity.Warning, isEnabledByDefault: true, customTags: [WellKnownDiagnosticTags.CompilationEnd]);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Dependency, ContractBody, Desktop];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(CheckReferences);
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.AssemblyName == "FileScope.Contracts")
            {
                start.RegisterOperationBlockAction(CheckBody);
            }
        });
    }

    private static void CheckReferences(CompilationAnalysisContext context)
    {
        var source = context.Compilation.AssemblyName;
        if (source == null) return;
        var portable = source is "FileScope.Core" or "DuplicateFinder.Core" or "FileScope.Contracts" or "FileScope.Presentation";
        foreach (var reference in context.Compilation.ReferencedAssemblyNames)
        {
            var target = reference.Name;
            // WindowsBase is also a facade in the portable .NET reference pack.
            if (portable && target is "PresentationCore" or "PresentationFramework" or "System.Xaml")
            {
                context.ReportDiagnostic(Diagnostic.Create(Desktop, Location.None, target, source));
            }
            if ((target.StartsWith("FileScope.", StringComparison.Ordinal) || target.StartsWith("DuplicateFinder.", StringComparison.Ordinal))
                && !Allowed(source, target))
            {
                context.ReportDiagnostic(Diagnostic.Create(Dependency, Location.None, source, target));
            }
        }
    }

    private static bool Allowed(string source, string target) => source switch
    {
        "FileScope.Contracts" => false,
        "FileScope.Core" or "FileScope.Shared" or "FileScope.UI" or "FileScope.Presentation" => target == "FileScope.Contracts",
        // The existing scanner shares FileScope's analysis services. Its boundary is a separate decision.
        "DuplicateFinder.Core" => target is "FileScope.Contracts" or "FileScope.Core",
        "FileScope.App" or "DuplicateFinder.App" =>
            target is "FileScope.Contracts" or "FileScope.Core" or "FileScope.Shared" or "FileScope.UI" or "FileScope.Presentation"
            || (source == "DuplicateFinder.App" && target == "DuplicateFinder.Core"),
        _ => true
    };

    private static void CheckBody(OperationBlockAnalysisContext context)
    {
        if (context.OwningSymbol is not IMethodSymbol { IsImplicitlyDeclared: false } method) return;
        // Optional parameters produce operation blocks even when the declaration has no body.
        if (context.OperationBlocks.All(block => block.Kind == OperationKind.ParameterInitializer)) return;
        context.ReportDiagnostic(Diagnostic.Create(ContractBody, method.Locations[0], method.ToDisplayString()));
    }
}
