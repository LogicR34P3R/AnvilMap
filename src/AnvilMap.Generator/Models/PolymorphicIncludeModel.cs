namespace AnvilMap.Generator;

internal sealed record PolymorphicIncludeModel(
    TypeModel DerivedSource,
    TypeModel DerivedDestination,
    bool PassContext = false,
    int SourceDepth = 0,
    string? CustomMethodName = null,
    bool DerivedIsPolymorphic = false,
    IncludePredicateModel? Predicate = null)
{
    public string MethodName => CustomMethodName ?? "To" + DerivedDestination.SimpleName;
}

internal sealed record IncludePredicateModel(
    string Method,
    bool AcceptsContext,
    string? ProjectionTemplate,
    string ProjectionFailureReason)
{
    public string Call(string source) => $"{Method}({source}{(AcceptsContext ? ", context" : "")})";
}
