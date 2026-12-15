namespace AnvilMap;

/// <summary>
/// Builds the destination with a static factory method instead of a constructor, for types whose
/// constructor the generator can't call (e.g. a type from an external SDK whose constructor
/// arguments are computed or have no matching property).
/// </summary>
/// <remarks>
/// The method's signature is <c>static TDestination Method(TSource source)</c>, or with the
/// mapping's context as a second parameter. It's declared on the type carrying the mapping
/// attribute. After it returns, the destination's settable properties are still mapped as usual
/// (use <c>[MapIgnore]</c> to keep the factory's value); get-only, <c>init</c>-only and
/// <c>required</c> properties are left to the factory. The mapping has no two-argument
/// <c>To{Dest}(source, destination)</c> overload.
///
/// The SQL projection inlines the factory when <see cref="InlineInProjection"/> is set and its body
/// is a single <c>new TDestination(...)</c> expression; otherwise the mapping has no projection.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
public sealed class MapFactoryAttribute : Attribute
{
    /// <summary>
    /// Declares that the mapping to <paramref name="destinationType"/> builds its instance with the
    /// static method named <paramref name="factoryMethod"/>.
    /// </summary>
    public MapFactoryAttribute(Type destinationType, string factoryMethod)
    {
        DestinationType = destinationType;
        FactoryMethod = factoryMethod;
    }

    /// <summary>The mapping this factory applies to.</summary>
    public Type DestinationType { get; }

    /// <summary>The name of the static factory method.</summary>
    public string FactoryMethod { get; }

    /// <summary>
    /// Splice the factory's body into the SQL projection. The body must be a single
    /// <c>new TDestination(...)</c> expression (optionally with an object initializer) that only
    /// uses the source parameter.
    /// </summary>
    public bool InlineInProjection { get; set; }

    /// <summary>
    /// The name of another factory method with the same signature (without the context) to inline
    /// into the SQL projection instead, for when the factory itself can't be translated.
    /// Implies <see cref="InlineInProjection"/>.
    /// </summary>
    public string? ProjectUsing { get; set; }
}
