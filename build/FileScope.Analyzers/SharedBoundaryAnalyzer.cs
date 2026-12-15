using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace FileScope.Analyzers;

/// <summary>Checks shared UI and presentation code, including method groups passed to delegates.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class SharedBoundaryAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor CoreCall = new(
        "FSARCH001", "Keep Core calls out of shared code",
        "Move the call or reference to '{0}' from '{1}' into the application",
        "Architecture", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor FileAccess = new(
        "FSARCH004", "Keep file access out of shared UI and presentation",
        "Let the application handle file access to '{0}' requested by '{1}'",
        "Architecture", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [CoreCall, FileAccess];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.AssemblyName is "FileScope.Shared" or "FileScope.UI" or "FileScope.Presentation")
            {
                start.RegisterOperationAction(Check, OperationKind.Invocation, OperationKind.MethodReference,
                    OperationKind.ObjectCreation, OperationKind.PropertyReference);
            }
        });
    }

    private static void Check(OperationAnalysisContext context)
    {
        var operation = context.Operation;
        ISymbol? member = operation switch
        {
            IInvocationOperation call => call.TargetMethod,
            IMethodReferenceOperation reference => reference.Method,
            IObjectCreationOperation creation => creation.Constructor,
            IPropertyReferenceOperation property => property.Property,
            _ => null
        };
        if (member?.ContainingType is not { } type || operation.IsImplicit) return;

        // Existing data contracts (e.g. checksum keys and signature results) remain usable during #85.
        if (operation is IInvocationOperation or IMethodReferenceOperation &&
            member.ContainingAssembly?.Name is "FileScope.Core" or "DuplicateFinder.Core")
        {
            Report(context, CoreCall, member);
        }
        else if (IsFileAccess(type, member) && IsPresentation(context.ContainingSymbol.ContainingNamespace))
        {
            Report(context, FileAccess, member);
        }
    }

    private static bool IsPresentation(INamespaceSymbol scope)
    {
        // Settings storage and Windows shell services also live in Shared and have their own I/O duties.
        for (var current = scope; !current.IsGlobalNamespace; current = current.ContainingNamespace)
        {
            if (current.ToDisplayString() is "FileScope.Shared.Controls" or "FileScope.Shared.Dialogs"
                or "FileScope.Shared.Presentation" or "FileScope.UI" or "FileScope.Presentation")
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsFileAccess(INamedTypeSymbol type, ISymbol member)
    {
        var matches = type.Name switch
        {
            "File" or "Directory" or "FileInfo" or "DirectoryInfo" or "FileSystemInfo" or "FileStream" => true,
            // Reading an embedded resource via a stream is a normal UI operation.
            "StreamReader" or "StreamWriter" => member is IMethodSymbol { MethodKind: MethodKind.Constructor } ctor
                && ctor.Parameters.Length > 0 && ctor.Parameters[0].Type.SpecialType == SpecialType.System_String,
            _ => false
        };
        return matches && type.ContainingNamespace.ToDisplayString() == "System.IO";
    }

    private static void Report(OperationAnalysisContext context, DiagnosticDescriptor rule, ISymbol member)
    {
        // nameof(info.Length) binds a property symbol without reading the file.
        for (var parent = context.Operation.Parent; parent != null; parent = parent.Parent)
        {
            if (parent is INameOfOperation) return;
        }
        context.ReportDiagnostic(Diagnostic.Create(rule, context.Operation.Syntax.GetLocation(),
            member.ToDisplayString(), context.ContainingSymbol.ContainingType.Name));
    }
}
