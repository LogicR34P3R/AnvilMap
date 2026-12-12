using System.ComponentModel;

namespace AnvilMap;

/// <summary>
/// Marks the class holding an assembly's generated mapping methods, so the generator running in
/// a referencing project can find them. Applied by the generator; not meant for use in your own
/// code.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class GeneratedMappingsAttribute : Attribute
{
}
