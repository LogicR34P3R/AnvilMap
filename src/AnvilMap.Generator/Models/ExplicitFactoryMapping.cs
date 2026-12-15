namespace AnvilMap.Generator;

internal sealed record ExplicitFactoryMapping(
    string FactoryMethodName,
    bool InlineInProjection,
    string? ProjectionMethodName);
