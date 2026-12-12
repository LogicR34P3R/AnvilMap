namespace AnvilMap.Generator;

internal sealed record ExplicitConditionMapping(
    string DestinationProperty,
    string ConditionMethodName,
    bool IncludeInProjection = false);
