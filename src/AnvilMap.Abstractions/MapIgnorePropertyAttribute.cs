namespace AnvilMap;

/// <summary>
/// Leaves <see cref="DestinationProperty"/> on <see cref="DestinationType"/> unmapped for the
/// mapping declared on the decorated type. The class-level counterpart of
/// <see cref="MapIgnoreAttribute"/>, for when the destination type can't or shouldn't carry the
/// attribute itself - typically on a <see cref="MapBetweenAttribute"/> configuration class, but it
/// works alongside <see cref="MapToAttribute"/> and <see cref="MapFromAttribute"/> too.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
public sealed class MapIgnorePropertyAttribute : Attribute
{
    /// <summary>
    /// Leaves <paramref name="destinationProperty"/> on <paramref name="destinationType"/> unmapped.
    /// </summary>
    public MapIgnorePropertyAttribute(Type destinationType, string destinationProperty)
    {
        DestinationType = destinationType;
        DestinationProperty = destinationProperty;
    }

    /// <summary>
    /// The mapping this applies to: the destination type, or the source type alongside
    /// <see cref="MapFromAttribute"/>, as for the other companion attributes.
    /// </summary>
    public Type DestinationType { get; }

    /// <summary>The destination property to leave unmapped.</summary>
    public string DestinationProperty { get; }
}
