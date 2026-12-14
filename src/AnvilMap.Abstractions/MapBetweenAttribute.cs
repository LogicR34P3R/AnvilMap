namespace AnvilMap;

/// <summary>
/// Declares a mapping from <see cref="SourceType"/> to <see cref="DestinationType"/> on a separate
/// configuration class, for types that can't or shouldn't carry mapping attributes themselves
/// (types in projects that mustn't reference each other, generated types, or mappings grouped by
/// feature). Generates exactly what <see cref="MapToAttribute"/> on the source type would, in the
/// same generated class.
/// </summary>
/// <remarks>
/// One mapping pair per class. Companion attributes
/// (<see cref="MapPropertyAttribute"/>, <see cref="MapUsingAttribute"/>,
/// <see cref="MapConditionAttribute"/>, <see cref="MapDefaultAttribute"/>,
/// <see cref="MapIncludeAttribute"/>, <see cref="MapCollectionKeyAttribute"/>,
/// <see cref="MapIgnorePropertyAttribute"/>) go on the same class and name
/// <see cref="DestinationType"/> as their first argument, as they would alongside
/// <see cref="MapToAttribute"/>. Converter and condition methods are looked up on this class and
/// must be <c>internal</c> or <c>public</c>, as must the class itself. Group several pair classes
/// by nesting them inside an ordinary static class.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class MapBetweenAttribute : Attribute
{
    /// <summary>Declares a mapping from <paramref name="sourceType"/> to <paramref name="destinationType"/>.</summary>
    public MapBetweenAttribute(Type sourceType, Type destinationType)
    {
        SourceType = sourceType;
        DestinationType = destinationType;
    }

    /// <summary>The type mapped from.</summary>
    public Type SourceType { get; }

    /// <summary>The type mapped to.</summary>
    public Type DestinationType { get; }

    /// <summary>See <see cref="MapToAttribute.GenerateReverse"/> - behaves identically here.</summary>
    public bool GenerateReverse { get; set; }

    /// <summary>See <see cref="MapToAttribute.MaxDepth"/> - behaves identically here.</summary>
    public int MaxDepth { get; set; }

    /// <summary>See <see cref="MapToAttribute.UpdateNestedInPlace"/> - behaves identically here.</summary>
    public bool UpdateNestedInPlace { get; set; }

    /// <summary>See <see cref="MapToAttribute.SkipNullSourceValues"/> - behaves identically here.</summary>
    public bool SkipNullSourceValues { get; set; }

    /// <summary>See <see cref="MapToAttribute.Context"/> - behaves identically here.</summary>
    public Type? Context { get; set; }

    /// <summary>See <see cref="MapToAttribute.MethodName"/> - behaves identically here.</summary>
    public string? MethodName { get; set; }

    /// <summary>See <see cref="MapToAttribute.ReverseMethodName"/> - behaves identically here.</summary>
    public string? ReverseMethodName { get; set; }

    /// <summary>See <see cref="MapToAttribute.OnTypeMismatch"/> - behaves identically here.</summary>
    public TypeMismatchBehavior OnTypeMismatch { get; set; }

    /// <summary>See <see cref="MapToAttribute.StrictProjection"/> - behaves identically here.</summary>
    public bool StrictProjection { get; set; }
}
