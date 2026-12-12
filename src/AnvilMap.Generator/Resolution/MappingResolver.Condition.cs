using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap.CodeFixContracts;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

// [MapCondition] resolution: finds the static bool method it names on the method-host type
// (the type that physically carries [MapTo]/[MapFrom] and its companion attributes - the
// source type for a [MapTo]-declared mapping, but possibly the destination type for a
// [MapFrom]-declared one), in either the one-arg or two-arg accepted signature.
internal static partial class MappingResolver
{
    // Prefers the signature taking the most (TSource, TDestination?, TContext) arguments, so
    // a condition can inspect the destination's current state. The method itself is looked up
    // on methodHost, but its parameter types must still match source/destination exactly -
    // methodHost only decides *where* the method may be declared, not what it's shaped like.
    private static ConditionResolution ResolveCondition(
        Compilation compilation,
        INamedTypeSymbol methodHost,
        INamedTypeSymbol source,
        INamedTypeSymbol destination,
        IPropertySymbol destinationProperty,
        IReadOnlyDictionary<string, ExplicitConditionMapping> explicitConditions,
        ITypeSymbol? context,
        Action<Diagnostic>? report)
    {
        if (!explicitConditions.TryGetValue(destinationProperty.Name, out var explicitCondition))
        {
            return new ConditionResolution(true, null, false, false);
        }

        var conditionName = explicitCondition.ConditionMethodName;

        var candidates = methodHost.GetMembers(conditionName)
            .OfType<IMethodSymbol>()
            .Where(m => m.IsStatic &&
                m.ReturnType.SpecialType == SpecialType.System_Boolean &&
                m.Parameters.Length >= 1 &&
                SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, source))
            .ToArray();

        bool IsDestination(IParameterSymbol parameter) => SymbolEqualityComparer.Default.Equals(parameter.Type, destination);
        bool IsContext(IParameterSymbol parameter) => AcceptsContext(compilation, context, parameter.Type);

        var chosen =
            candidates.FirstOrDefault(m => m.Parameters.Length == 3 && IsDestination(m.Parameters[1]) && IsContext(m.Parameters[2])) ??
            candidates.FirstOrDefault(m => m.Parameters.Length == 2 && IsDestination(m.Parameters[1])) ??
            candidates.FirstOrDefault(m => m.Parameters.Length == 2 && IsContext(m.Parameters[1])) ??
            candidates.FirstOrDefault(m => m.Parameters.Length == 1);

        if (chosen is not null && ReportIfInaccessible(chosen, destinationProperty, source, report))
        {
            return new ConditionResolution(false, null, false, false);
        }

        if (chosen is not null)
        {
            var acceptsDestination = chosen.Parameters.Length >= 2 && IsDestination(chosen.Parameters[1]);
            var acceptsContext = chosen.Parameters.Length == 3 || (chosen.Parameters.Length == 2 && !acceptsDestination);

            return new ConditionResolution(true, conditionName, acceptsDestination, acceptsContext, chosen, explicitCondition.IncludeInProjection);
        }

        // Properties let AnvilMap.CodeFixes locate the method-host type (where the stub
        // is inserted) and the source type (the stub's required parameter type - these differ
        // for a [MapFrom]-declared mapping, where the method lives on the destination but its
        // first parameter is still TSource) without parsing the message text. ReturnType is
        // always "bool" here - a [MapCondition] stub's signature never varies.
        report?.Invoke(Diagnostic.Create(
            Diagnostics.ConditionMethodNotFound,
            destinationProperty.Locations.FirstOrDefault() ?? Location.None,
            new StubMethodDiagnosticProperties(GetMetadataName(methodHost), GetMetadataName(source), conditionName, "bool")
                .ToImmutableDictionary(),
            source.ToDisplayString(),
            destinationProperty.Name,
            conditionName,
            destination.ToDisplayString()));

        return new ConditionResolution(false, null, false, false);
    }

    // Success = false means AM004 or AM038 was already reported; caller skips the property.
    private readonly record struct ConditionResolution(
        bool Success,
        string? MethodName,
        bool AcceptsDestination,
        bool AcceptsContext,
        IMethodSymbol? Method = null,
        bool IncludeInProjection = false);
}
