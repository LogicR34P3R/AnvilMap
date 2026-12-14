namespace AnvilMap.Generator;

internal sealed record PolymorphicIncludeModel(TypeModel DerivedSource, TypeModel DerivedDestination, bool PassContext = false, int SourceDepth = 0, string? CustomMethodName = null, bool DerivedIsPolymorphic = false)
{
    public string MethodName => CustomMethodName ?? "To" + DerivedDestination.SimpleName;
}
