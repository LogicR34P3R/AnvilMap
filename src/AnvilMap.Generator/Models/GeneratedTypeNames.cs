using System.Collections.Generic;

namespace AnvilMap.Generator;

// MappingsClass: this project's public, per-assembly class name (GeneratedMappings_{Assembly}).
// ReferencedClasses: referenced projects' equivalents, fully qualified, for the dispatcher to chain to.
internal sealed record GeneratedTypeNames(string MappingsClass, IReadOnlyList<string> ReferencedClasses, IReadOnlyList<string> ReferencedProjectionClasses, IReadOnlyList<string> ReferencedContextClasses);
