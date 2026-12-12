using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal static partial class MappingEmitter
{
    private static List<MappingModel> ReportContextMappingsNotDispatchable(List<MappingModel> mappings, Action<Diagnostic>? report)
    {
        var dispatchable = new List<MappingModel>(mappings.Count);

        foreach (var mapping in mappings)
        {
            if (mapping.Context is null)
            {
                dispatchable.Add(mapping);
                continue;
            }

            report?.Invoke(Diagnostic.Create(
                Diagnostics.ContextMappingNotDispatchable,
                Location.None,
                mapping.Source.DisplayName,
                mapping.Destination.DisplayName,
                mapping.Context.DisplayName,
                $"To{mapping.Destination.SimpleName}"));
        }

        return dispatchable;
    }

    private static string ContextParameter(MappingModel mapping)
        => mapping.Context is null ? "" : $", {mapping.Context.FullyQualifiedName} context";

    private static string ContextArgument(MappingModel mapping)
        => mapping.Context is null ? "" : ", context";

    private static string ContextOnly(PropertyMappingModel property)
        => property.PassContext ? "context" : "";

    private static string ContextSuffix(PropertyMappingModel property)
        => property.PassContext ? ", context" : "";

    private static string ConverterCall(PropertyMappingModel property, string sourceExpression)
        => $"{property.MethodHostType!.FullyQualifiedName}.{property.ConverterMethodName}({sourceExpression}{(property.ConverterAcceptsContext ? ", context" : "")})";
}
