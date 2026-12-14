namespace AnvilMap;

/// <summary>
/// Declares that a runtime instance of a derived source type should produce a correspondingly
/// derived destination type instead of the base destination when mapped through the decorated
/// type's own <c>To{Dest}()</c> method. Placed on the base source type alongside its own
/// <see cref="MapToAttribute"/> (or on the base destination type alongside
/// <see cref="MapFromAttribute"/>) - one <see cref="MapIncludeAttribute"/> per derived pair. Both
/// the derived source and derived destination type must independently carry their own
/// <see cref="MapToAttribute"/>/<see cref="MapFromAttribute"/> mapping, and each must derive
/// (directly or through intermediate types) from the decorated type's own source/destination respectively.
/// </summary>
/// <remarks>
/// Can also be placed on a destination type decorated with <see cref="MapFromAttribute"/>
/// instead of on the source - in that case, pass the source type as <c>destinationType</c>,
/// matching <see cref="MapFromAttribute"/>'s own argument (the same convention
/// <see cref="MapPropertyAttribute"/>/<see cref="MapConditionAttribute"/>/
/// <see cref="MapUsingAttribute"/>/<see cref="MapDefaultAttribute"/> already use).
///
/// The base source and destination may be interfaces or abstract classes. With an abstract or
/// interface destination, a source whose runtime type matches no include throws
/// <see cref="InvalidOperationException"/>, since there is nothing to construct.
///
/// The two-argument <c>To{Dest}(source, destination)</c> overload updates the existing destination
/// through the derived mapping that matches the source's runtime type, as long as every derived
/// mapping has a two-argument overload itself. When the destination's runtime type doesn't match,
/// it throws, or with <c>OnTypeMismatch = TypeMismatchBehavior.Replace</c> returns a new instance of
/// the right type. Its <c>ProjectTo{Dest}()</c> projection is a chain of type tests, one per derived pair. Combining
/// <see cref="MapToAttribute.GenerateReverse"/> with <see cref="MapIncludeAttribute"/> isn't
/// supported, since reversing a type-switch has no runtime-type signal to switch back on
/// without a discriminator property.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
public sealed class MapIncludeAttribute : Attribute
{
    /// <summary>
    /// Declares that <paramref name="derivedSourceType"/> should map to
    /// <paramref name="derivedDestinationType"/> instead of <paramref name="destinationType"/>
    /// whenever the decorated type's runtime instance is actually a
    /// <paramref name="derivedSourceType"/>.
    /// </summary>
    public MapIncludeAttribute(Type destinationType, Type derivedSourceType, Type derivedDestinationType)
    {
        DestinationType = destinationType;
        DerivedSourceType = derivedSourceType;
        DerivedDestinationType = derivedDestinationType;
    }

    /// <summary>The mapping this include augments (see the remarks above for the <see cref="MapFromAttribute"/> case).</summary>
    public Type DestinationType { get; }

    /// <summary>The derived source type dispatched to at runtime.</summary>
    public Type DerivedSourceType { get; }

    /// <summary>The derived destination type <see cref="DerivedSourceType"/> maps to.</summary>
    public Type DerivedDestinationType { get; }

    /// <summary>
    /// When <see langword="true"/>, the derived mapping also uses this mapping's per-property
    /// configuration ([MapProperty], [MapUsing], [MapCondition], [MapDefault], [MapCollectionKey]
    /// and a [MapIgnore] scoped to this mapping's source type), so it doesn't have to be repeated on
    /// every derived type. Configuration the derived mapping declares for a property replaces all of
    /// this mapping's configuration for that property.
    /// </summary>
    public bool InheritConfiguration { get; set; }
}
