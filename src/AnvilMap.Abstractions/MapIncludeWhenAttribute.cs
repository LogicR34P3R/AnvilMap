namespace AnvilMap;

/// <summary>
/// Declares that the decorated mapping produces <see cref="DerivedDestinationType"/> instead of
/// its own destination whenever the static <c>bool</c> method named by <see cref="Predicate"/>
/// returns <see langword="true"/> for the source. Use it when the destination type depends on a
/// value of the source (such as a kind or discriminator property) rather than on the source's
/// runtime type, which is what <see cref="MapIncludeAttribute"/> switches on.
/// </summary>
/// <remarks>
/// Placed next to <see cref="MapToAttribute"/> (or <see cref="MapFromAttribute"/>, passing the
/// source type as <c>destinationType</c>), one attribute per derived destination. The source type
/// needs a mapping of its own to <see cref="DerivedDestinationType"/>, and
/// <see cref="DerivedDestinationType"/> must derive from the mapping's destination.
///
/// The predicate is a static method on the decorated type, <c>bool Method(TSource)</c> or
/// <c>bool Method(TSource, TContext)</c> when the mapping has a context. Predicates are tried in
/// declaration order, before any <see cref="MapIncludeAttribute"/> type test. When none matches,
/// the source is mapped by the mapping itself, or, for an abstract destination, an
/// <see cref="InvalidOperationException"/> is thrown.
///
/// The two-argument <c>To{Dest}(source, destination)</c> overload updates the existing instance
/// through the matching derived mapping, and follows <c>OnTypeMismatch</c> when the instance has
/// another type, just as with <see cref="MapIncludeAttribute"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
public sealed class MapIncludeWhenAttribute : Attribute
{
    /// <summary>
    /// Declares that the mapping to <paramref name="destinationType"/> produces
    /// <paramref name="derivedDestinationType"/> when <paramref name="predicate"/> returns
    /// <see langword="true"/> for the source.
    /// </summary>
    public MapIncludeWhenAttribute(Type destinationType, Type derivedDestinationType, string predicate)
    {
        DestinationType = destinationType;
        DerivedDestinationType = derivedDestinationType;
        Predicate = predicate;
    }

    /// <summary>The mapping this include augments (see the remarks above for the <see cref="MapFromAttribute"/> case).</summary>
    public Type DestinationType { get; }

    /// <summary>The derived destination type produced when <see cref="Predicate"/> returns <see langword="true"/>.</summary>
    public Type DerivedDestinationType { get; }

    /// <summary>The name of the static <c>bool</c> method on the decorated type that picks this destination.</summary>
    public string Predicate { get; }

    /// <summary>
    /// When <see langword="true"/>, the derived mapping also uses this mapping's per-property
    /// configuration, as with <see cref="MapIncludeAttribute.InheritConfiguration"/>.
    /// </summary>
    public bool InheritConfiguration { get; set; }

    /// <summary>
    /// When <see langword="true"/>, <c>ProjectTo{Dest}()</c> inlines the predicate's body (a single
    /// expression, taking only the source) into the projection's conditional, so the choice is
    /// made by the database. Without it, no projection is generated for this mapping.
    /// </summary>
    public bool InlineInProjection { get; set; }
}
