using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal static partial class MappingEmitter
{
    private const string NoTwoArgOverloadCauses =
        "its destination has init-only properties, is built through a constructor, or is a polymorphic [MapInclude] mapping";

    // Runs after resolution because it needs the element/nested mapping's own finished model.
    private static List<MappingModel> ValidateInPlaceUpdates(List<MappingModel> mappings, Action<Diagnostic>? report)
    {
        var byPair = mappings.ToDictionary(m => (m.Source.FullyQualifiedName, m.Destination.FullyQualifiedName));
        var result = new List<MappingModel>(mappings.Count);

        foreach (var mapping in mappings)
        {
            if (!mapping.Properties.Any(p => p.CollectionKey is not null || p.UpdateNestedInPlace))
            {
                result.Add(mapping);
                continue;
            }

            var properties = new List<PropertyMappingModel>(mapping.Properties.Count);

            foreach (var property in mapping.Properties)
            {
                var validated = property;

                if (property.CollectionKey is not null)
                {
                    var reason = !mapping.SupportsUpdateInPlace
                        ? $"'{mapping.Source.DisplayName}' -> '{mapping.Destination.DisplayName}' itself has no two-argument overload, so there's never an existing collection to update"
                        : property.ReferencedMapping is { SupportsUpdateInPlace: false }
                            ? $"the element mapping '{property.ElementSourceType!.DisplayName}' -> '{property.ElementDestinationType!.DisplayName}' from a referenced project has no two-argument overload to update existing items with ({NoTwoArgOverloadCauses})"
                        : FindTarget(byPair, property.ElementSourceType!, property.ElementDestinationType!) is { SupportsUpdateInPlace: false } element
                            ? $"the element mapping '{element.Source.DisplayName}' -> '{element.Destination.DisplayName}' has no two-argument overload to update existing items with ({NoTwoArgOverloadCauses})"
                            : null;

                    if (reason is not null)
                    {
                        Report(Diagnostics.MapCollectionKeyNotApplicable, mapping, property, reason, report);
                        validated = validated with { CollectionKey = null };
                    }
                }

                if (property.UpdateNestedInPlace)
                {
                    var nested = FindTarget(byPair, property.SourceType, property.DestinationType);
                    var supportsUpdateInPlace = property.ReferencedMapping?.SupportsUpdateInPlace ?? nested?.SupportsUpdateInPlace;

                    if (supportsUpdateInPlace == false)
                    {
                        Report(
                            Diagnostics.NestedUpdateInPlaceNotApplicable,
                            mapping,
                            property,
                            $"the nested mapping '{property.SourceType.DisplayName}' -> '{property.DestinationType.DisplayName}' has no two-argument overload to update the existing instance with ({NoTwoArgOverloadCauses})",
                            report);
                    }

                    if (supportsUpdateInPlace != true)
                    {
                        validated = validated with { UpdateNestedInPlace = false };
                    }
                }

                properties.Add(validated);
            }

            result.Add(mapping with { Properties = properties });
        }

        return result;
    }

    private static MappingModel? FindTarget(
        Dictionary<(string, string), MappingModel> byPair, TypeModel source, TypeModel destination)
        => byPair.TryGetValue((source.FullyQualifiedName, destination.FullyQualifiedName), out var target) ? target : null;

    private static void Report(
        DiagnosticDescriptor descriptor, MappingModel mapping, PropertyMappingModel property, string reason, Action<Diagnostic>? report)
        => report?.Invoke(Diagnostic.Create(
            descriptor,
            Location.None,
            property.DestinationPropertyName,
            mapping.Source.DisplayName,
            mapping.Destination.DisplayName,
            reason));

    private static void EmitKeyedCollectionUpdate(CodeWriter writer, PropertyMappingModel property, bool useNullableReferenceTypes)
    {
        var key = property.CollectionKey!;
        var sourceCollection = $"source.{property.SourcePropertyName}";
        var destinationCollection = $"destination.{property.DestinationPropertyName}";
        var elementType = property.ElementDestinationType!.FullyQualifiedName;
        var toElement = $"To{property.ElementDestinationType.SimpleName}";
        var replacement = BuildValueExpression(property with { SourceIsNullable = false, CollectionKey = null }, useNullableReferenceTypes);

        using (property.SourceIsNullable && property.SkipNullSourcePaths is null ? writer.Block($"if ({sourceCollection} != null)") : writer.Block())
        {
            writer.WriteLine($"if ({destinationCollection} == null)");
            using (writer.Block())
            {
                writer.WriteLine($"{destinationCollection} = {replacement};");
            }

            writer.WriteLine("else");
            using (writer.Block())
            {
                writer.WriteLine($"var existing = new global::System.Collections.Generic.Dictionary<{key.KeyType.FullyQualifiedName}, {elementType}>();");
                writer.WriteLine($"foreach (var item in {destinationCollection})");
                using (writer.Block())
                {
                    if (key.KeyNullable)
                    {
                        writer.WriteLine($"if (item.{key.DestinationElementKey} == null) continue;");
                    }

                    writer.WriteLine($"if (existing.ContainsKey(item.{key.DestinationElementKey}))");
                    using (writer.Indent())
                    {
                        writer.WriteLine($"throw new global::System.InvalidOperationException(\"Duplicate key '\" + item.{key.DestinationElementKey} + \"' in destination collection '{property.DestinationPropertyName}'.\");");
                    }

                    writer.WriteLine($"existing.Add(item.{key.DestinationElementKey}, item);");
                }

                var nullGuard = key.KeyNullable ? $"item.{key.SourceElementKey} != null && " : "";

                writer.WriteLine($"foreach (var item in {sourceCollection})");
                using (writer.Block())
                {
                    writer.WriteLine($"if ({nullGuard}existing.TryGetValue(item.{key.SourceElementKey}, out var match))");
                    using (writer.Block())
                    {
                        writer.WriteLine($"existing.Remove(item.{key.SourceElementKey});");
                        writer.WriteLine($"item.{toElement}(match{ContextSuffix(property)});");
                    }

                    writer.WriteLine("else");
                    using (writer.Block())
                    {
                        writer.WriteLine($"{destinationCollection}.Add(item.{toElement}({ContextOnly(property)}));");
                    }
                }

                if (key.RemoveUnmatched)
                {
                    writer.WriteLine("foreach (var stale in existing.Values)");
                    using (writer.Indent())
                    {
                        writer.WriteLine($"{destinationCollection}.Remove(stale);");
                    }
                }
            }
        }
    }

    private static void EmitNestedUpdateInPlace(CodeWriter writer, PropertyMappingModel property, bool useNullableReferenceTypes)
    {
        var sourceValue = $"source.{property.SourcePropertyName}";
        var destinationValue = $"destination.{property.DestinationPropertyName}";
        var toNested = $"To{property.DestinationType.SimpleName}";

        if (property.SourceIsNullable && property.SkipNullSourcePaths is null)
        {
            writer.WriteLine($"if ({sourceValue} == null)");
            using (writer.Indent())
            {
                writer.WriteLine($"{destinationValue} = null{(useNullableReferenceTypes ? "!" : "")};");
            }

            writer.WriteLine($"else if ({destinationValue} == null)");
        }
        else
        {
            writer.WriteLine($"if ({destinationValue} == null)");
        }

        using (writer.Indent())
        {
            writer.WriteLine($"{destinationValue} = {sourceValue}.{toNested}({ContextOnly(property)});");
        }

        writer.WriteLine("else");
        using (writer.Indent())
        {
            writer.WriteLine($"{sourceValue}.{toNested}({destinationValue}{ContextSuffix(property)});");
        }
    }
}
