namespace AnvilMap.Generator;

// What the consumer's own Compilation/LanguageVersion supports, computed once in
// MappingSourceGenerator.Initialize and threaded through MappingEmitter.Emit as a single value
// instead of one loose bool parameter per capability. Every flag here is the same "ask the
// Compilation, never assume from a TFM name" pattern: CanUseFrozenDictionary via
// GetTypeByMetadataName, the LanguageVersion-gated flags via the consumer's own CSharpParseOptions.
internal sealed record ConsumerCapabilities(
    bool CanUseFrozenDictionary,
    bool UseNullableReferenceTypes,
    bool UseCSharp14,
    // The trimming-annotation attributes (UnconditionalSuppressMessage/DynamicDependency/
    // DynamicallyAccessedMemberTypes), absent on netstandard2.0/older net TFMs.
    bool CanSuppressTrimWarnings,
    // AnvilMap.GeneratedMappingsAttribute, absent from an AnvilMap.Abstractions older than this generator.
    bool CanMarkGeneratedMappings = false,
    // Microsoft.Extensions.DependencyInjection.Abstractions is referenced, so AddAnvilMap() is emitted.
    bool CanEmitServiceCollectionExtension = false);
