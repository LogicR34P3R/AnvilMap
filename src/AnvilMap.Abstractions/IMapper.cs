namespace AnvilMap;

/// <summary>
/// DI-friendly entry point for the generated mappings, for call sites that need a single
/// injectable service rather than calling the generated <c>To{Dest}()</c> extension methods
/// directly (<c>services.AddAnvilMap()</c>, or
/// <c>services.AddSingleton&lt;IMapper, AnvilMapService&gt;()</c>). The generator emits an
/// internal <c>AnvilMapService</c> in each project, which implements this interface by
/// dispatching to the same generated mapping methods the extension-method call sites use, in that
/// project and every project it references - there is no separate runtime configuration,
/// reflection, or setup step involved.
/// </summary>
public interface IMapper
{
    /// <summary>
    /// Maps <paramref name="source"/> to a new <typeparamref name="TDestination"/> instance,
    /// resolving which generated mapping to use from <paramref name="source"/>'s runtime type.
    /// Throws <see cref="InvalidOperationException"/> if no <see cref="MapToAttribute"/>
    /// declaration produced a mapping from that type to <typeparamref name="TDestination"/>.
    /// </summary>
    TDestination Map<TDestination>(object source);

    /// <summary>
    /// Maps <paramref name="source"/> to a new <typeparamref name="TDestination"/> instance.
    /// Prefer this overload over <see cref="Map{TDestination}(object)"/> when the source type
    /// is known at the call site, since it avoids the runtime type lookup.
    /// </summary>
    TDestination Map<TSource, TDestination>(TSource source);

    /// <summary>
    /// Maps <paramref name="source"/> into the already-constructed <paramref name="destination"/>
    /// instance, overwriting its mapped properties in place. Not generated for destination
    /// types with <c>init</c>-only properties or built through a constructor, since those can't be populated after
    /// construction (see diagnostic AM008) - calling this overload for such a
    /// <typeparamref name="TDestination"/> throws <see cref="InvalidOperationException"/>.
    /// </summary>
    TDestination Map<TSource, TDestination>(TSource source, TDestination destination);

    /// <summary>
    /// Maps <paramref name="source"/> to a new <typeparamref name="TDestination"/> instance,
    /// resolved by its runtime type, passing <paramref name="context"/> to a mapping declared with a
    /// <c>Context</c> (and on to every nested mapping that takes it). A mapping without a
    /// <c>Context</c> ignores it. Throws <see cref="InvalidOperationException"/> if no mapping
    /// exists for that pair, or if <paramref name="context"/> isn't of the mapping's context type.
    /// </summary>
    TDestination Map<TDestination>(object source, object context);

    /// <summary>
    /// Maps <paramref name="source"/> into the already-constructed <paramref name="destination"/>,
    /// passing <paramref name="context"/> as <see cref="Map{TDestination}(object, object)"/> does.
    /// For a polymorphic mapping the returned instance can differ from
    /// <paramref name="destination"/> (see <c>OnTypeMismatch</c>), so use the return value.
    /// </summary>
    TDestination Map<TSource, TDestination>(TSource source, TDestination destination, object context);

    /// <summary>
    /// Projects <paramref name="source"/> to <typeparamref name="TDestination"/> with the generated,
    /// query-provider-translatable projection for <paramref name="source"/>'s element type (the
    /// same expression the <c>ProjectTo{Dest}()</c> extension method uses), so a query provider
    /// such as EF Core selects only the mapped columns. Throws
    /// <see cref="InvalidOperationException"/> if no projection was generated for that pair.
    /// </summary>
    IQueryable<TDestination> ProjectedTo<TDestination>(IQueryable source);
}
