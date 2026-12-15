using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

// The fully-resolved result of MappingResolver.Resolve - only successfully matched
// properties. The only input MappingEmitter reads; it never looks back at Roslyn symbols.
// ConstructorParameterProperties is null unless DestinationHasParameterlessConstructor is
// false and MappingResolver found a constructor whose parameters (in this order) all match
// already-resolved, unconditioned properties by name and type - e.g. a positional record's
// synthesized constructor. When set, MappingEmitter builds `new Dest(args...) { rest... }`
// instead of `new Dest() { ... }` / `new Dest { ... }`. Includes is null/empty for every
// non-polymorphic mapping, set only when the declaration carried at least one validated
// [MapInclude].
internal sealed record MappingModel(
    TypeModel Source,
    TypeModel Destination,
    IReadOnlyList<PropertyMappingModel> Properties,
    bool DestinationHasParameterlessConstructor = true,
    int MaxDepth = 0,
    IReadOnlyList<string>? ConstructorParameterProperties = null,
    IReadOnlyList<PolymorphicIncludeModel>? Includes = null,
    TypeModel? Context = null,
    string? CustomMethodName = null,
    bool DestinationIsAbstract = false,
    bool ReplaceOnTypeMismatch = false,
    bool IncludesSupportUpdateInPlace = false,
    bool? StrictProjection = null,
    Location? Location = null,
    string? ConstructorMismatchReason = null,
    FactoryModel? Factory = null)
{
    public string MethodName => CustomMethodName ?? "To" + Destination.SimpleName;

    public string ProjectionMethodName => "Project" + MethodName;

    public bool IsPolymorphic => Includes is { Count: > 0 };

    public bool BaseSupportsUpdateInPlace =>
        Factory is null &&
        ConstructorParameterProperties is not { Count: > 0 } &&
        !Properties.Any(p => p.DestinationIsInitOnly);

    public bool SupportsUpdateInPlace =>
        IsPolymorphic
            ? IncludesSupportUpdateInPlace && (DestinationIsAbstract || BaseSupportsUpdateInPlace)
            : BaseSupportsUpdateInPlace;

    public bool UpdateInPlaceMayReplace => IsPolymorphic && ReplaceOnTypeMismatch;
}
