namespace AnvilMap.Generator;

internal sealed record FactoryModel(
    TypeModel MethodHost,
    string MethodName,
    bool AcceptsContext,
    string? ProjectionTemplate,
    bool ProjectionTemplateHasInitializer,
    string? ProjectionFailureReason);
