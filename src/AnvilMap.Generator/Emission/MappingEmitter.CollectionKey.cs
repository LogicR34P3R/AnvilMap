using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal static partial class MappingEmitter
{
    // Runs after resolution because it needs the element mapping's own finished model.
    private static List<MappingModel> ValidateCollectionKeys(List<MappingModel> mappings, Action<Diagnostic>? report)
    {
        var byPair = mappings.ToDictionary(m => (m.Source.FullyQualifiedName, m.Destination.FullyQualifiedName));
        var result = new List<MappingModel>(mappings.Count);

        foreach (var mapping in mappings)
        {
            if (!mapping.Properties.Any(p => p.CollectionKey is not null))
            {
                result.Add(mapping);
                continue;
            }

            var properties = new List<PropertyMappingModel>(mapping.Properties.Count);

            foreach (var property in mapping.Properties)
            {
                if (property.CollectionKey is null)
                {
                    properties.Add(property);
                    continue;
                }

                var reason = !mapping.SupportsUpdateInPlace
                    ? $"'{mapping.Source.DisplayName}' -> '{mapping.Destination.DisplayName}' itself has no two-argument overload, so there's never an existing collection to update"
                    : byPair.TryGetValue((property.ElementSourceType!.FullyQualifiedName, property.ElementDestinationType!.FullyQualifiedName), out var element) && !element.SupportsUpdateInPlace
                        ? $"the element mapping '{element.Source.DisplayName}' -> '{element.Destination.DisplayName}' has no two-argument overload to update existing items with (its destination has init-only properties, is built through a constructor, or is a polymorphic [MapInclude] mapping)"
                        : null;

                if (reason is not null)
                {
                    report?.Invoke(Diagnostic.Create(
                        Diagnostics.MapCollectionKeyNotApplicable,
                        Location.None,
                        property.DestinationPropertyName,
                        mapping.Source.DisplayName,
                        mapping.Destination.DisplayName,
                        reason));
                }

                properties.Add(reason is null ? property : property with { CollectionKey = null });
            }

            result.Add(mapping with { Properties = properties });
        }

        return result;
    }

    private static void EmitKeyedCollectionUpdate(CodeWriter writer, PropertyMappingModel property, bool useNullableReferenceTypes)
    {
        var key = property.CollectionKey!;
        var sourceCollection = $"source.{property.SourcePropertyName}";
        var destinationCollection = $"destination.{property.DestinationPropertyName}";
        var elementType = property.ElementDestinationType!.FullyQualifiedName;
        var toElement = $"To{property.ElementDestinationType.SimpleName}";
        var replacement = BuildValueExpression(property with { SourceIsNullable = false, CollectionKey = null }, useNullableReferenceTypes);

        using (property.SourceIsNullable ? writer.Block($"if ({sourceCollection} != null)") : writer.Block())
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
                        writer.WriteLine($"item.{toElement}(match);");
                    }

                    writer.WriteLine("else");
                    using (writer.Block())
                    {
                        writer.WriteLine($"{destinationCollection}.Add(item.{toElement}());");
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
}
