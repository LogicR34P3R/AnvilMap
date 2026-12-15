using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal static partial class MappingResolver
{
    private sealed class ExplicitConfiguration
    {
        public Dictionary<string, string> Properties { get; } = new();
        public Dictionary<string, ExplicitConditionMapping> Conditions { get; } = new();
        public Dictionary<string, ExplicitConverterMapping> Converters { get; } = new();
        public Dictionary<string, string?> Defaults { get; } = new();
        public Dictionary<string, ExplicitCollectionKeyMapping> CollectionKeys { get; } = new();
        public Dictionary<string, string> Ignores { get; } = new();

        // Destination property -> the base declaration whose attributes configure it; its method
        // host and types are what converter/condition methods are looked up against.
        public Dictionary<string, MappingDeclaration> InheritedFrom { get; } = new();

        public HashSet<string> OwnProperties { get; } = new();

        public List<INamedTypeSymbol> InheritedSources { get; } = new();

        public IEnumerable<string> ConfiguredProperties =>
            Properties.Keys
                .Concat(Conditions.Keys)
                .Concat(Converters.Keys)
                .Concat(Defaults.Keys)
                .Concat(CollectionKeys.Keys)
                .Concat(Ignores.Keys)
                .Distinct();

        public MappingDeclaration OwnerOf(string destinationProperty, MappingDeclaration declaration)
            => InheritedFrom.TryGetValue(destinationProperty, out var owner) ? owner : declaration;

        public bool IgnoresForInheritedSource(string destinationProperty, INamedTypeSymbol ignoredSource)
            => !OwnProperties.Contains(destinationProperty) &&
               InheritedSources.Contains(ignoredSource, SymbolEqualityComparer.Default);
    }

    // Last-declared wins within one declaration (AM017 reports the duplicates separately).
    private static ExplicitConfiguration BuildExplicitConfiguration(MappingGraph graph, MappingDeclaration declaration)
    {
        var configuration = new ExplicitConfiguration();

        foreach (var mapping in declaration.ExplicitProperties)
        {
            configuration.Properties[mapping.DestinationProperty] = mapping.SourceProperty;
        }

        foreach (var condition in declaration.ExplicitConditions)
        {
            configuration.Conditions[condition.DestinationProperty] = condition;
        }

        foreach (var converter in declaration.ExplicitConverters)
        {
            configuration.Converters[converter.DestinationProperty] = converter;
        }

        foreach (var @default in declaration.ExplicitDefaults)
        {
            configuration.Defaults[@default.DestinationProperty] = @default.DefaultValueLiteral;
        }

        foreach (var key in declaration.ExplicitCollectionKeys ?? System.Array.Empty<ExplicitCollectionKeyMapping>())
        {
            configuration.CollectionKeys[key.DestinationProperty] = key;
        }

        foreach (var ignored in declaration.ExplicitIgnores ?? System.Array.Empty<string>())
        {
            configuration.Ignores[ignored] = ignored;
        }

        configuration.OwnProperties.UnionWith(configuration.ConfiguredProperties);

        foreach (var baseDeclaration in FindInheritedBases(graph, declaration))
        {
            var inherited = BuildExplicitConfiguration(graph, baseDeclaration);
            var configured = new HashSet<string>(configuration.ConfiguredProperties);

            foreach (var name in inherited.ConfiguredProperties.Where(name => !configured.Contains(name)).ToList())
            {
                CopyEntry(inherited.Properties, configuration.Properties, name);
                CopyEntry(inherited.Conditions, configuration.Conditions, name);
                CopyEntry(inherited.Converters, configuration.Converters, name);
                CopyEntry(inherited.Defaults, configuration.Defaults, name);
                CopyEntry(inherited.CollectionKeys, configuration.CollectionKeys, name);
                CopyEntry(inherited.Ignores, configuration.Ignores, name);
                configuration.InheritedFrom[name] = inherited.OwnerOf(name, baseDeclaration);
            }

            configuration.InheritedSources.Add(baseDeclaration.SourceSymbol);
            configuration.InheritedSources.AddRange(inherited.InheritedSources);
        }

        return configuration;
    }

    private static void CopyEntry<T>(Dictionary<string, T> from, Dictionary<string, T> to, string name)
    {
        if (from.TryGetValue(name, out var value))
        {
            to[name] = value;
        }
    }

    // Every mapping that includes this pair with InheritConfiguration, nearest ancestor first so
    // its configuration wins. Requiring a strict ancestor on both sides keeps the walk finite.
    private static IEnumerable<MappingDeclaration> FindInheritedBases(MappingGraph graph, MappingDeclaration declaration)
        => graph.GetMappings()
            .Where(candidate =>
                DerivesFrom(declaration.DestinationSymbol, candidate.DestinationSymbol) &&
                candidate.ExplicitIncludes is { Count: > 0 } includes &&
                includes.Any(include =>
                    include.InheritConfiguration &&
                    include.DerivedSourceType == declaration.Source &&
                    include.DerivedDestinationType == declaration.Destination &&
                    (include.Predicate is null
                        ? DerivesFrom(declaration.SourceSymbol, candidate.SourceSymbol)
                        : SymbolEqualityComparer.Default.Equals(declaration.SourceSymbol, candidate.SourceSymbol))))
            .OrderByDescending(candidate => InheritanceDepth(candidate.SourceSymbol))
            .ToList();
}
