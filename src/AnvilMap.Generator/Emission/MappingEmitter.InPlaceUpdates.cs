using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal static partial class MappingEmitter
{
    private const string NoTwoArgOverloadCauses =
        "its destination has init-only properties, is built through a constructor, or is a polymorphic [MapInclude] mapping with a derived mapping that has none";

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
                    else if (FindTarget(byPair, property.ElementSourceType!, property.ElementDestinationType!) is { UpdateInPlaceMayReplace: true })
                    {
                        validated = validated with { UpdateInPlaceMayReplace = true };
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
                    else if (nested is { UpdateInPlaceMayReplace: true })
                    {
                        validated = validated with { UpdateInPlaceMayReplace = true };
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
        var toElement = $"{property.ElementMethodName}";
        var replacement = BuildValueExpression(property with { SourceIsNullable = false, CollectionKey = null }, useNullableReferenceTypes);

        if (key.TreatNullSourceAsEmpty)
        {
            writer.WriteLine($"if ({sourceCollection} == null)");
            using (writer.Block())
            {
                if (key.RemoveUnmatched)
                {
                    writer.WriteLine($"if ({destinationCollection} != null)");
                    using (writer.Block())
                    {
                        writer.WriteLine($"foreach (var stale in new global::System.Collections.Generic.List<{elementType}>({destinationCollection}))");
                        using (writer.Indent())
                        {
                            writer.WriteLine($"{destinationCollection}.Remove(stale);");
                        }
                    }
                }
            }

            writer.WriteLine("else");
        }

        using (property.SourceIsNullable && property.SkipNullSourcePaths is null && !key.TreatNullSourceAsEmpty ? writer.Block($"if ({sourceCollection} != null)") : writer.Block())
        {
            if (key.Rebuild is { } rebuild)
            {
                writer.WriteLine($"if ({destinationCollection} == null)");
                using (writer.Indent())
                {
                    writer.WriteLine($"{destinationCollection} = {rebuild.EmptyCollection};");
                }

                EmitRebuildingUpdate(writer, property, key, rebuild, sourceCollection, destinationCollection, elementType, toElement);
                return;
            }

            writer.WriteLine($"if ({destinationCollection} == null)");
            using (writer.Block())
            {
                writer.WriteLine($"{destinationCollection} = {replacement};");
            }

            writer.WriteLine("else");
            using (writer.Block())
            {
                if (key.MatchMethodName is not null)
                {
                    EmitPredicateMatching(writer, property, key, sourceCollection, destinationCollection, elementType, toElement);
                }
                else
                {
                    EmitKeyMatching(writer, property, key, sourceCollection, destinationCollection, elementType, toElement);
                }

                if (key.RemoveUnmatched && key.MatchDuplicatesInOrder && key.MatchMethodName is null)
                {
                    writer.WriteLine("foreach (var remaining in existing.Values)");
                    using (writer.Indent())
                    {
                        writer.WriteLine("foreach (var stale in remaining)");
                        using (writer.Indent())
                        {
                            writer.WriteLine($"{destinationCollection}.Remove(stale);");
                        }
                    }
                }
                else if (key.RemoveUnmatched)
                {
                    writer.WriteLine($"foreach (var stale in {(key.MatchMethodName is null ? "existing.Values" : "existing")})");
                    using (writer.Indent())
                    {
                        writer.WriteLine($"{destinationCollection}.Remove(stale);");
                    }
                }
            }
        }
    }

    private static void EmitRebuildingUpdate(
        CodeWriter writer,
        PropertyMappingModel property,
        CollectionKeyModel key,
        CollectionRebuildModel rebuild,
        string sourceCollection,
        string destinationCollection,
        string elementType,
        string toElement)
    {
        var list = "global::System.Collections.Generic.List";
        var create = $"rebuilt.Add(item.{toElement}({ContextOnly(property)}));";
        var update = $"rebuilt.Add(item.{toElement}(match{ContextSuffix(property)}));";

        writer.WriteLine($"var rebuilt = new {list}<{elementType}>();");

        if (rebuild.PoolMember is { } pool)
        {
            var part = key.Parts[0];
            var isNew = rebuild.IsNewMethodName is { } isNewMethod
                ? $"{rebuild.IsNewMethodHost!.FullyQualifiedName}.{isNewMethod}(item{(rebuild.IsNewAcceptsContext ? ", context" : "")})"
                : $"global::System.Collections.Generic.EqualityComparer<{part.KeyType.FullyQualifiedName}>.Default.Equals(item.{part.SourceElementKey}, default({part.KeyType.FullyQualifiedName}))";
            var message = $"\"No existing '{CodeWriter.Escape(property.ElementDestinationType!.DisplayName)}' with key '\" + item.{part.SourceElementKey} + \"' is left in the pool for '{property.DestinationPropertyName}'.\"";

            writer.WriteLine($"foreach (var item in {sourceCollection})");
            using (writer.Block())
            {
                writer.WriteLine($"if ({isNew})");
                using (writer.Indent())
                {
                    writer.WriteLine(create);
                }

                writer.WriteLine($"else if (context.{pool}.TryTake(item.{part.SourceElementKey}, out var match))");
                using (writer.Indent())
                {
                    writer.WriteLine(update);
                }

                writer.WriteLine("else");
                using (writer.Indent())
                {
                    writer.WriteLine($"throw new global::System.InvalidOperationException({message});");
                }
            }
        }
        else if (key.MatchMethodName is not null)
        {
            var matches = $"{key.MatchMethodHost!.FullyQualifiedName}.{key.MatchMethodName}(item, existing[candidateIndex]{(key.MatchAcceptsContext ? ", context" : "")})";

            writer.WriteLine($"var existing = new {list}<{elementType}>({destinationCollection});");
            writer.WriteLine($"foreach (var item in {sourceCollection})");
            using (writer.Block())
            {
                writer.WriteLine("var matchIndex = -1;");
                writer.WriteLine("for (var candidateIndex = 0; candidateIndex < existing.Count && matchIndex < 0; candidateIndex++)");
                using (writer.Block())
                {
                    writer.WriteLine($"if ({matches}) matchIndex = candidateIndex;");
                }

                writer.WriteLine("if (matchIndex >= 0)");
                using (writer.Block())
                {
                    writer.WriteLine("var match = existing[matchIndex];");
                    writer.WriteLine("existing.RemoveAt(matchIndex);");
                    writer.WriteLine(update);
                }

                writer.WriteLine("else");
                using (writer.Indent())
                {
                    writer.WriteLine(create);
                }
            }

            if (!key.RemoveUnmatched)
            {
                writer.WriteLine("rebuilt.AddRange(existing);");
            }
        }
        else
        {
            var keyType = Composite(key.Parts.Select(p => p.KeyType.FullyQualifiedName));
            var destinationKey = Composite(key.Parts.Select(p => $"item.{p.DestinationElementKey}"));
            var sourceKey = Composite(key.Parts.Select(p => $"item.{p.SourceElementKey}"));
            var nullableParts = key.Parts.Where(p => p.KeyNullable).ToList();
            var nullGuard = string.Concat(nullableParts.Select(p => $"item.{p.SourceElementKey} != null && "));
            var queued = key.MatchDuplicatesInOrder;
            var bucket = queued ? $"global::System.Collections.Generic.Queue<{elementType}>" : elementType;

            writer.WriteLine($"var untouched = new {list}<{elementType}>();");
            writer.WriteLine($"var existing = new global::System.Collections.Generic.Dictionary<{keyType}, {bucket}>();");
            writer.WriteLine($"foreach (var item in {destinationCollection})");
            using (writer.Block())
            {
                if (nullableParts.Count > 0)
                {
                    writer.WriteLine($"if ({string.Join(" || ", nullableParts.Select(p => $"item.{p.DestinationElementKey} == null"))})");
                    using (writer.Block())
                    {
                        writer.WriteLine("untouched.Add(item);");
                        writer.WriteLine("continue;");
                    }
                }

                if (queued)
                {
                    writer.WriteLine($"if (!existing.TryGetValue({destinationKey}, out var queue))");
                    using (writer.Block())
                    {
                        writer.WriteLine($"queue = new {bucket}();");
                        writer.WriteLine($"existing.Add({destinationKey}, queue);");
                    }

                    writer.WriteLine("queue.Enqueue(item);");
                }
                else
                {
                    writer.WriteLine($"if (existing.ContainsKey({destinationKey}))");
                    using (writer.Indent())
                    {
                        writer.WriteLine($"throw new global::System.InvalidOperationException(\"Duplicate key '\" + {destinationKey} + \"' in destination collection '{property.DestinationPropertyName}'.\");");
                    }

                    writer.WriteLine($"existing.Add({destinationKey}, item);");
                }
            }

            writer.WriteLine($"foreach (var item in {sourceCollection})");
            using (writer.Block())
            {
                if (queued)
                {
                    writer.WriteLine($"if ({nullGuard}existing.TryGetValue({sourceKey}, out var candidates) && candidates.Count > 0)");
                    using (writer.Block())
                    {
                        writer.WriteLine("var match = candidates.Dequeue();");
                        writer.WriteLine(update);
                    }
                }
                else
                {
                    writer.WriteLine($"if ({nullGuard}existing.TryGetValue({sourceKey}, out var match))");
                    using (writer.Block())
                    {
                        writer.WriteLine($"existing.Remove({sourceKey});");
                        writer.WriteLine(update);
                    }
                }

                writer.WriteLine("else");
                using (writer.Indent())
                {
                    writer.WriteLine(create);
                }
            }

            if (!key.RemoveUnmatched)
            {
                writer.WriteLine(queued
                    ? "foreach (var remaining in existing.Values) rebuilt.AddRange(remaining);"
                    : "rebuilt.AddRange(existing.Values);");
            }

            writer.WriteLine("rebuilt.AddRange(untouched);");
        }

        writer.WriteLine($"{destinationCollection}.Clear();");
        writer.WriteLine("for (var index = 0; index < rebuilt.Count; index++)");
        using (writer.Block())
        {
            writer.WriteLine("var element = rebuilt[index];");

            if (rebuild.ParentProperty is { } parent)
            {
                writer.WriteLine($"element.{parent} = destination;");
            }

            if (rebuild.OrderProperty is { } order)
            {
                writer.WriteLine($"element.{order} = index;");
            }

            writer.WriteLine($"{destinationCollection}.Add(element);");
        }
    }

    private static void EmitKeyMatching(
        CodeWriter writer,
        PropertyMappingModel property,
        CollectionKeyModel key,
        string sourceCollection,
        string destinationCollection,
        string elementType,
        string toElement)
    {
        var keyType = Composite(key.Parts.Select(p => p.KeyType.FullyQualifiedName));
        var destinationKey = Composite(key.Parts.Select(p => $"item.{p.DestinationElementKey}"));
        var sourceKey = Composite(key.Parts.Select(p => $"item.{p.SourceElementKey}"));
        var nullableParts = key.Parts.Where(p => p.KeyNullable).ToList();

        if (key.MatchDuplicatesInOrder)
        {
            EmitQueuedKeyMatching(writer, property, keyType, destinationKey, sourceKey, nullableParts, sourceCollection, destinationCollection, elementType, toElement);
            return;
        }

        writer.WriteLine($"var existing = new global::System.Collections.Generic.Dictionary<{keyType}, {elementType}>();");
        writer.WriteLine($"foreach (var item in {destinationCollection})");
        using (writer.Block())
        {
            if (nullableParts.Count > 0)
            {
                writer.WriteLine($"if ({string.Join(" || ", nullableParts.Select(p => $"item.{p.DestinationElementKey} == null"))}) continue;");
            }

            writer.WriteLine($"if (existing.ContainsKey({destinationKey}))");
            using (writer.Indent())
            {
                writer.WriteLine($"throw new global::System.InvalidOperationException(\"Duplicate key '\" + {destinationKey} + \"' in destination collection '{property.DestinationPropertyName}'.\");");
            }

            writer.WriteLine($"existing.Add({destinationKey}, item);");
        }

        var nullGuard = string.Concat(nullableParts.Select(p => $"item.{p.SourceElementKey} != null && "));

        writer.WriteLine($"foreach (var item in {sourceCollection})");
        using (writer.Block())
        {
            writer.WriteLine($"if ({nullGuard}existing.TryGetValue({sourceKey}, out var match))");
            using (writer.Block())
            {
                writer.WriteLine($"existing.Remove({sourceKey});");
                EmitMatchedUpdate(writer, property, destinationCollection, toElement);
            }

            writer.WriteLine("else");
            using (writer.Block())
            {
                writer.WriteLine($"{destinationCollection}.Add(item.{toElement}({ContextOnly(property)}));");
            }
        }
    }

    private static void EmitQueuedKeyMatching(
        CodeWriter writer,
        PropertyMappingModel property,
        string keyType,
        string destinationKey,
        string sourceKey,
        IReadOnlyList<CollectionKeyPart> nullableParts,
        string sourceCollection,
        string destinationCollection,
        string elementType,
        string toElement)
    {
        var queueType = $"global::System.Collections.Generic.Queue<{elementType}>";

        writer.WriteLine($"var existing = new global::System.Collections.Generic.Dictionary<{keyType}, {queueType}>();");
        writer.WriteLine($"foreach (var item in {destinationCollection})");
        using (writer.Block())
        {
            if (nullableParts.Count > 0)
            {
                writer.WriteLine($"if ({string.Join(" || ", nullableParts.Select(p => $"item.{p.DestinationElementKey} == null"))}) continue;");
            }

            writer.WriteLine($"if (!existing.TryGetValue({destinationKey}, out var queue))");
            using (writer.Block())
            {
                writer.WriteLine($"queue = new {queueType}();");
                writer.WriteLine($"existing.Add({destinationKey}, queue);");
            }

            writer.WriteLine("queue.Enqueue(item);");
        }

        var nullGuard = string.Concat(nullableParts.Select(p => $"item.{p.SourceElementKey} != null && "));

        writer.WriteLine($"foreach (var item in {sourceCollection})");
        using (writer.Block())
        {
            writer.WriteLine($"if ({nullGuard}existing.TryGetValue({sourceKey}, out var candidates) && candidates.Count > 0)");
            using (writer.Block())
            {
                writer.WriteLine("var match = candidates.Dequeue();");
                EmitMatchedUpdate(writer, property, destinationCollection, toElement);
            }

            writer.WriteLine("else");
            using (writer.Block())
            {
                writer.WriteLine($"{destinationCollection}.Add(item.{toElement}({ContextOnly(property)}));");
            }
        }
    }

    private static void EmitPredicateMatching(
        CodeWriter writer,
        PropertyMappingModel property,
        CollectionKeyModel key,
        string sourceCollection,
        string destinationCollection,
        string elementType,
        string toElement)
    {
        var matches = $"{key.MatchMethodHost!.FullyQualifiedName}.{key.MatchMethodName}(item, existing[candidateIndex]{(key.MatchAcceptsContext ? ", context" : "")})";

        writer.WriteLine($"var existing = new global::System.Collections.Generic.List<{elementType}>({destinationCollection});");
        writer.WriteLine($"foreach (var item in {sourceCollection})");
        using (writer.Block())
        {
            writer.WriteLine("var matchIndex = -1;");
            writer.WriteLine("for (var candidateIndex = 0; candidateIndex < existing.Count; candidateIndex++)");
            using (writer.Block())
            {
                writer.WriteLine($"if ({matches})");
                using (writer.Block())
                {
                    writer.WriteLine("matchIndex = candidateIndex;");
                    writer.WriteLine("break;");
                }
            }

            writer.WriteLine("if (matchIndex >= 0)");
            using (writer.Block())
            {
                writer.WriteLine("var match = existing[matchIndex];");
                writer.WriteLine("existing.RemoveAt(matchIndex);");
                EmitMatchedUpdate(writer, property, destinationCollection, toElement);
            }

            writer.WriteLine("else");
            using (writer.Block())
            {
                writer.WriteLine($"{destinationCollection}.Add(item.{toElement}({ContextOnly(property)}));");
            }
        }
    }

    private static string Composite(IEnumerable<string> parts)
    {
        var list = parts.ToList();
        return list.Count == 1 ? list[0] : $"({string.Join(", ", list)})";
    }

    private static void EmitNestedUpdateInPlace(CodeWriter writer, PropertyMappingModel property, bool useNullableReferenceTypes)
    {
        var sourceValue = $"source.{property.SourcePropertyName}";
        var destinationValue = $"destination.{property.DestinationPropertyName}";
        var toNested = $"{property.NestedMethodName}";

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
            writer.WriteLine(property.UpdateInPlaceMayReplace
                ? $"{destinationValue} = {sourceValue}.{toNested}({destinationValue}{ContextSuffix(property)});"
                : $"{sourceValue}.{toNested}({destinationValue}{ContextSuffix(property)});");
        }
    }

    private static void EmitMatchedUpdate(CodeWriter writer, PropertyMappingModel property, string destinationCollection, string toElement)
    {
        if (!property.UpdateInPlaceMayReplace)
        {
            writer.WriteLine($"item.{toElement}(match{ContextSuffix(property)});");
            return;
        }

        writer.WriteLine($"var updated = item.{toElement}(match{ContextSuffix(property)});");
        writer.WriteLine("if (!object.ReferenceEquals(updated, match))");
        using (writer.Block())
        {
            writer.WriteLine($"if ({destinationCollection} is global::System.Collections.Generic.IList<{property.ElementDestinationType!.FullyQualifiedName}> list)");
            using (writer.Block())
            {
                writer.WriteLine("list[list.IndexOf(match)] = updated;");
            }

            writer.WriteLine("else");
            using (writer.Block())
            {
                writer.WriteLine($"{destinationCollection}.Remove(match);");
                writer.WriteLine($"{destinationCollection}.Add(updated);");
            }
        }
    }
}
