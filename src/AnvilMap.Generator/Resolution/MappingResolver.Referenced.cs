using System.Collections.Generic;

namespace AnvilMap.Generator;

internal static partial class MappingResolver
{
    private static void MarkReferencedMappings(MappingGraph graph, List<PropertyMappingModel> properties)
    {
        for (var i = 0; i < properties.Count; i++)
        {
            var property = properties[i];
            var (calledSource, calledDestination) = property.Kind switch
            {
                PropertyMappingKind.Nested => (property.SourceType, property.DestinationType),
                PropertyMappingKind.Enumerable => (property.ElementSourceType, property.ElementDestinationType),
                _ => (null, null)
            };

            if (calledSource is null || calledDestination is null)
            {
                continue;
            }

            if (graph.TryGetMapping(calledSource.FullyQualifiedName, calledDestination.FullyQualifiedName, out var declaration))
            {
                properties[i] = property with { CalledMethodName = declaration.CustomMethodName };
            }
            else if (graph.FindReferenced(calledSource.FullyQualifiedName, calledDestination.FullyQualifiedName) is { } referenced)
            {
                properties[i] = property with { ReferencedMapping = referenced, CalledMethodName = referenced.MethodName };
            }
        }
    }
}
