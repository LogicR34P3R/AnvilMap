namespace AnvilMap;

/// <summary>
/// Declares that the decorated source type generates a mapping to the destination type
/// passed to the constructor: a <c>To{Dest}()</c> extension method, a SQL-projection
/// <c>ProjectTo{Dest}()</c> extension method (for <c>IQueryable&lt;TSource&gt;</c>), and an
/// entry in the generated dispatcher and <see cref="IMapper"/> service. Repeatable - decorate
/// the same source type with multiple <see cref="MapToAttribute"/> instances to generate
/// mappings to multiple destination types.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
public sealed class MapToAttribute : Attribute
{
    /// <summary>Declares a mapping from the decorated type to <paramref name="destinationType"/>.</summary>
    public MapToAttribute(Type destinationType) => DestinationType = destinationType;

    /// <summary>The type this mapping produces.</summary>
    public Type DestinationType { get; }

    /// <summary>
    /// When <see langword="true"/>, also generates the reverse mapping (from
    /// <see cref="DestinationType"/> back to the decorated source type).
    /// <see cref="MapConditionAttribute"/> and <see cref="MapUsingAttribute"/> declarations are
    /// not carried over to the reverse mapping, since their named methods are tied to the
    /// original source type - declare a separate attribute on the destination type if the
    /// reverse direction needs one.
    /// </summary>
    public bool GenerateReverse { get; set; }

    /// <summary>
    /// Guards a mapping that directly maps into itself (e.g. a <c>Category</c> whose
    /// <c>Children</c>/<c>Parent</c> also map to <c>Category</c>) against unbounded
    /// recursion on a cyclic runtime object graph. 0 (the default) means unlimited,
    /// matching prior behavior. Only guards properties whose type is this exact
    /// source/destination pair — it does not detect indirect cycles across multiple
    /// different <see cref="MapToAttribute"/> declarations.
    /// </summary>
    public int MaxDepth { get; set; }

    /// <summary>
    /// When <see langword="true"/>, the two-argument <c>To{Dest}(source, destination)</c> overload
    /// maps each nested object onto the destination's existing instance (keeping its identity,
    /// e.g. an EF Core tracked entity) instead of replacing it with a new one. A
    /// <see langword="null"/> destination instance is still replaced, and a <see langword="null"/>
    /// source sets the destination to <see langword="null"/>. Falls back to replacement, with an
    /// AM032 diagnostic, for a nested mapping that has no two-argument overload of its own.
    /// </summary>
    public bool UpdateNestedInPlace { get; set; }

    /// <summary>
    /// When <see langword="true"/>, a source property whose value is <see langword="null"/> leaves the
    /// destination property unchanged instead of overwriting it, so a partial (patch) DTO only
    /// updates the fields it carries. Applies wherever properties are assigned onto a destination;
    /// values that go into a constructor or object initializer are still always passed. A property
    /// with a [MapDefault] substitutes its default instead (AM036).
    /// </summary>
    public bool SkipNullSourceValues { get; set; }

    /// <summary>
    /// A type passed into every generated mapping method as an extra <c>context</c> argument:
    /// <c>To{Dest}(source, context)</c> and <c>To{Dest}(source, destination, context)</c> replace
    /// the context-free overloads. <see cref="MapUsingAttribute"/> converters and
    /// <see cref="MapConditionAttribute"/> conditions may take it as a trailing parameter, and it
    /// is passed on to nested mappings that declare a compatible <see cref="Context"/> of their
    /// own. Use it to give conversions state such as preloaded lookups or a repository, without
    /// any runtime service resolution. A mapping with a context isn't reachable through the
    /// generic dispatcher or <see cref="IMapper"/>, and a context-taking converter is left out of
    /// SQL projections.
    /// </summary>
    public Type? Context { get; set; }
}
