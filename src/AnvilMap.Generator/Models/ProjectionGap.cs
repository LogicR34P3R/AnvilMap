using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal sealed record ProjectionGap(
    MappingModel Owner,
    string? PropertyName,
    DiagnosticDescriptor Descriptor,
    object[] Arguments,
    string Reason);
