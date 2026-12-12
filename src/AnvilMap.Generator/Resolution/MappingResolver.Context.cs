using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AnvilMap.Generator;

internal static partial class MappingResolver
{
    private static bool AcceptsContext(Compilation compilation, ITypeSymbol? context, ITypeSymbol parameter)
        => context is not null &&
           (SymbolEqualityComparer.Default.Equals(context, parameter) ||
            (compilation is CSharpCompilation csharpCompilation && csharpCompilation.ClassifyConversion(context, parameter).IsImplicit));

    // False means AM033 was reported and the caller has to skip whatever needed the callee.
    private static bool TryResolveContextPassing(
        Compilation compilation,
        MappingDeclaration caller,
        MappingDeclaration callee,
        string usage,
        Action<Diagnostic>? report,
        out bool passContext)
    {
        passContext = false;

        if (callee.ContextSymbol is null)
        {
            return true;
        }

        if (AcceptsContext(compilation, caller.ContextSymbol, callee.ContextSymbol))
        {
            passContext = true;
            return true;
        }

        var reason = caller.Context is null
            ? "this mapping has no Context"
            : $"this mapping's Context '{caller.Context.DisplayName}' isn't implicitly convertible to it";

        report?.Invoke(Diagnostic.Create(
            Diagnostics.ContextNotSupplied,
            caller.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
            caller.Source.DisplayName,
            caller.Destination.DisplayName,
            callee.Source.DisplayName,
            callee.Destination.DisplayName,
            usage,
            callee.Context!.DisplayName,
            reason));

        return false;
    }

    private static MappingDeclaration? FindCalledMapping(
        MappingGraph graph, KindResolution resolution, ITypeSymbol sourceType, ITypeSymbol destinationType)
    {
        var (calledSource, calledDestination) = resolution.Kind switch
        {
            PropertyMappingKind.Nested => (sourceType, destinationType),
            PropertyMappingKind.Enumerable => (resolution.ElementSource, resolution.ElementDestination),
            _ => (null, null)
        };

        if (calledSource is null || calledDestination is null ||
            SymbolEqualityComparer.Default.Equals(calledSource, calledDestination))
        {
            return null;
        }

        return graph.TryGetMapping(TypeModel.From(calledSource).FullyQualifiedName, TypeModel.From(calledDestination).FullyQualifiedName, out var callee)
            ? callee
            : null;
    }
}
