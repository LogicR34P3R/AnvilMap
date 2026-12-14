namespace AnvilMap;

/// <summary>
/// What the two-argument <c>To{Dest}(source, destination)</c> overload of a polymorphic
/// (<see cref="MapIncludeAttribute"/>) mapping does when the existing destination's runtime type
/// isn't the one the source's runtime type maps to.
/// </summary>
public enum TypeMismatchBehavior
{
    /// <summary>
    /// Throw <see cref="System.InvalidOperationException"/> and leave the destination untouched.
    /// The safe choice for tracked entities, where silently swapping an instance under the same key
    /// causes tracking conflicts or orphaned rows.
    /// </summary>
    Throw,

    /// <summary>
    /// Map the source to a new instance of the right type and return that instead. The caller has
    /// to use the return value; a keyed collection update or <c>UpdateNestedInPlace</c> puts the new
    /// instance in place of the old one.
    /// </summary>
    Replace
}
