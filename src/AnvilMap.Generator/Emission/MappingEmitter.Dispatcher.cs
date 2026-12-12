using System.Collections.Generic;

namespace AnvilMap.Generator;

// Type-keyed dispatch: (source type, destination type) -> the right To{Dest}() call, plus
// the IMapper service. For callers that don't know concrete types at compile time; prefer the
// statically-typed To{Dest}() extension method otherwise. Each project's tables live on its
// public GeneratedMappings_{Assembly} class behind TryMap/TryMapInto; the internal
// GeneratedMappings dispatcher chains its own tables and every referenced project's, so the
// composition root covers them all. Uses FrozenDictionary when the consumer's target framework
// has it (.NET 8+), a plain Dictionary otherwise - same lookup semantics either way.
internal static partial class MappingEmitter
{
    private static void EmitDispatchTables(
        CodeWriter writer,
        IReadOnlyCollection<MappingModel> mappings,
        ConsumerCapabilities capabilities)
    {
        var useFrozenDictionary = capabilities.CanUseFrozenDictionary;
        var mapType = useFrozenDictionary
            ? "FrozenDictionary<(Type Source, Type Destination), Func<object, object>>"
            : "Dictionary<(Type Source, Type Destination), Func<object, object>>";
        var mapIntoType = useFrozenDictionary
            ? "FrozenDictionary<(Type Source, Type Destination), Func<object, object, object>>"
            : "Dictionary<(Type Source, Type Destination), Func<object, object, object>>";
        var freeze = useFrozenDictionary ? ".ToFrozenDictionary()" : "";

        var byPair = new Dictionary<(string Source, string Destination), MappingModel>();

        foreach (var mapping in mappings)
        {
            byPair[(mapping.Source.FullyQualifiedName, mapping.Destination.FullyQualifiedName)] = mapping;
        }

        // Emitted into the generated file itself so a consumer can see which implementation
        // they got without reading this generator's source.
        writer.WriteLine(useFrozenDictionary
            ? "// System.Collections.Frozen.FrozenDictionary is available on this target framework (.NET 8+) - used below."
            : "// System.Collections.Frozen.FrozenDictionary is not available on this target framework (requires .NET 8+) - falling back to Dictionary.");
        writer.WriteLine($"private static readonly {mapType} _map =");
        using (writer.Indent())
        {
            writer.WriteLine("new Dictionary<(Type, Type), Func<object, object>>");
            using (writer.Block(closeSuffix: $"{freeze};"))
            {
                foreach (var mapping in mappings)
                {
                    var source = mapping.Source.FullyQualifiedName;
                    var destination = mapping.Destination.FullyQualifiedName;
                    var simpleName = mapping.Destination.SimpleName;

                    writer.WriteLine($"[(typeof({source}), typeof({destination}))] = s => (({source})s).To{simpleName}(),");

                    // Keyed by source.GetType() (the runtime type), so a derived type needs its
                    // own entry too, or polymorphic dispatch through this table would never find it.
                    if (mapping.Includes is { Count: > 0 } includes)
                    {
                        foreach (var include in includes)
                        {
                            writer.WriteLine($"[(typeof({include.DerivedSource.FullyQualifiedName}), typeof({destination}))] = s => (({include.DerivedSource.FullyQualifiedName})s).To{include.DerivedDestination.SimpleName}(),");
                        }

                        // Types only reachable through an included mapping's own includes; the
                        // base method's type switch already routes them to the right level.
                        foreach (var transitiveSource in CollectTransitiveIncludeSources(mapping, byPair))
                        {
                            writer.WriteLine($"[(typeof({transitiveSource}), typeof({destination}))] = s => (({source})s).To{simpleName}(),");
                        }
                    }
                }
            }
        }

        writer.WriteLine();

        writer.WriteLine($"private static readonly {mapIntoType} _mapInto =");
        using (writer.Indent())
        {
            writer.WriteLine("new Dictionary<(Type, Type), Func<object, object, object>>");
            using (writer.Block(closeSuffix: $"{freeze};"))
            {
                foreach (var mapping in mappings)
                {
                    // Mirrors the imperative emitter: no two-arg overload for init-only or
                    // constructor-built destinations (AM008) or a polymorphic [MapInclude] mapping (AM027), so
                    // there's nothing for this table to dispatch to.
                    if (!mapping.SupportsUpdateInPlace)
                    {
                        continue;
                    }

                    var source = mapping.Source.FullyQualifiedName;
                    var destination = mapping.Destination.FullyQualifiedName;
                    var simpleName = mapping.Destination.SimpleName;

                    writer.WriteLine($"[(typeof({source}), typeof({destination}))] = (s, d) => (({source})s).To{simpleName}(({destination})d),");
                }
            }
        }

        writer.WriteLine();
        var nullable = capabilities.UseNullableReferenceTypes ? "?" : "";
        var nullValue = capabilities.UseNullableReferenceTypes ? "null!" : "null";

        writer.Summary("Used by the generic dispatcher of this and referencing projects; call <c>GeneratedMappings.Map</c> or <see cref=\"global::AnvilMap.IMapper\"/> instead.");
        writer.WriteLine(EditorBrowsableNever);
        writer.WriteLine($"public static bool TryMap(object source, Type destinationType, out object{nullable} result)");
        using (writer.Block())
        {
            writer.WriteLine("if (_map.TryGetValue((source.GetType(), destinationType), out var mapper))");
            using (writer.Block())
            {
                writer.WriteLine("result = mapper(source);");
                writer.WriteLine("return true;");
            }

            writer.WriteLine();
            writer.WriteLine($"result = {nullValue};");
            writer.WriteLine("return false;");
        }

        writer.WriteLine();

        writer.Summary("Used by the generic dispatcher of this and referencing projects; call <c>GeneratedMappings.Map</c> or <see cref=\"global::AnvilMap.IMapper\"/> instead.");
        writer.WriteLine(EditorBrowsableNever);
        writer.WriteLine($"public static bool TryMapInto(object source, object destination, out object{nullable} result)");
        using (writer.Block())
        {
            writer.WriteLine("if (_mapInto.TryGetValue((source.GetType(), destination.GetType()), out var mapper))");
            using (writer.Block())
            {
                writer.WriteLine("result = mapper(source, destination);");
                writer.WriteLine("return true;");
            }

            writer.WriteLine();
            writer.WriteLine($"result = {nullValue};");
            writer.WriteLine("return false;");
        }
    }

    private const string EditorBrowsableNever =
        "[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]";

    // Internal, so every project has its own without colliding. It tries this project's tables,
    // then each referenced project's, in the order ReferencedMappings found them.
    private static void EmitGenericDispatcher(
        CodeWriter writer,
        string? ownMappingsClass,
        IReadOnlyList<string> referencedClasses,
        IReadOnlyList<(string Type, string Name)> projectionFields,
        ConsumerCapabilities capabilities)
    {
        var tables = new List<string>();
        if (ownMappingsClass is not null)
        {
            tables.Add(ownMappingsClass);
        }

        tables.AddRange(referencedClasses);

        var nullable = capabilities.UseNullableReferenceTypes ? "?" : "";
        var bang = capabilities.UseNullableReferenceTypes ? "!" : "";

        writer.Summary("Maps between types by their runtime types, across this project's generated mappings and those of the projects it references.");
        using (writer.Block("internal static class GeneratedMappings"))
        {
            // Same-project code written against the old single public class still finds these.
            foreach (var (type, name) in projectionFields)
            {
                writer.Summary($"Same as <see cref=\"{ownMappingsClass}.{name}\"/>.");
                writer.WriteLine($"public static {type} {name} => {ownMappingsClass}.{name};");
                writer.WriteLine();
            }

            writer.Summary("Maps <paramref name=\"source\"/> to a new <typeparamref name=\"TDestination\"/> instance, resolved by its runtime type.");
            writer.WriteLine("public static TDestination Map<TDestination>(object source)");
            using (writer.Block())
            {
                writer.WriteLine("if (source is null) throw new ArgumentNullException(nameof(source));");
                EmitTryChain(writer, tables, "TryMap(source, typeof(TDestination), out result)", nullable, bang);
                writer.WriteLine("throw new global::System.InvalidOperationException(");
                using (writer.Indent())
                {
                    writer.WriteLine("$\"No generated mapping exists from {source.GetType()} to {typeof(TDestination)}.\");");
                }
            }

            writer.WriteLine();

            writer.Summary("Maps <paramref name=\"source\"/> to a new <typeparamref name=\"TDestination\"/> instance.");
            writer.WriteLine("public static TDestination Map<TSource, TDestination>(TSource source)");
            using (writer.Block())
            {
                // `is null` against an open generic type parameter needs C# 8+ (CS8511 below that);
                // ReferenceEquals works on every version.
                writer.WriteLine("if (object.ReferenceEquals(source, null)) throw new ArgumentNullException(nameof(source));");
                EmitTryChain(writer, tables, "TryMap(source, typeof(TDestination), out result)", nullable, bang);
                writer.WriteLine("throw new global::System.InvalidOperationException(");
                using (writer.Indent())
                {
                    writer.WriteLine("$\"No generated mapping exists from {typeof(TSource)} to {typeof(TDestination)}.\");");
                }
            }

            writer.WriteLine();

            writer.Summary("Maps <paramref name=\"source\"/> into the existing <paramref name=\"destination\"/> instance, overwriting its mapped properties in place.");
            writer.WriteLine("public static TDestination Map<TSource, TDestination>(TSource source, TDestination destination)");
            using (writer.Block())
            {
                writer.WriteLine("if (object.ReferenceEquals(source, null)) throw new ArgumentNullException(nameof(source));");
                writer.WriteLine("if (object.ReferenceEquals(destination, null)) throw new ArgumentNullException(nameof(destination));");
                EmitTryChain(writer, tables, "TryMapInto(source, destination, out result)", nullable, bang);
                writer.WriteLine("throw new global::System.InvalidOperationException(");
                using (writer.Indent())
                {
                    writer.WriteLine("$\"No generated mapping exists from {typeof(TSource)} to {typeof(TDestination)}.\");");
                }
            }
        }
    }

    private static void EmitTryChain(CodeWriter writer, IReadOnlyList<string> tables, string call, string nullable, string bang)
    {
        if (tables.Count == 0)
        {
            return;
        }

        writer.WriteLine($"object{nullable} result;");
        foreach (var table in tables)
        {
            writer.WriteLine($"if ({table}.{call}) return (TDestination)result{bang};");
        }
    }

    private static IEnumerable<string> CollectTransitiveIncludeSources(
        MappingModel mapping,
        IReadOnlyDictionary<(string Source, string Destination), MappingModel> byPair)
    {
        var seen = new HashSet<string> { mapping.Source.FullyQualifiedName };
        var pending = new Queue<PolymorphicIncludeModel>();

        foreach (var include in mapping.Includes!)
        {
            seen.Add(include.DerivedSource.FullyQualifiedName);
            pending.Enqueue(include);
        }

        while (pending.Count > 0)
        {
            var include = pending.Dequeue();

            if (!byPair.TryGetValue((include.DerivedSource.FullyQualifiedName, include.DerivedDestination.FullyQualifiedName), out var included) ||
                included.Includes is not { Count: > 0 } nestedIncludes)
            {
                continue;
            }

            foreach (var nested in nestedIncludes)
            {
                if (seen.Add(nested.DerivedSource.FullyQualifiedName))
                {
                    pending.Enqueue(nested);
                    yield return nested.DerivedSource.FullyQualifiedName;
                }
            }
        }
    }

    private static void EmitMapperService(CodeWriter writer)
    {
        writer.Summary("The <see cref=\"global::AnvilMap.IMapper\"/> implementation for this project, covering its own generated mappings and those of the projects it references.");
        using (writer.Block("internal sealed class AnvilMapService : global::AnvilMap.IMapper"))
        {
            writer.WriteLine("/// <inheritdoc/>");
            writer.WriteLine("public TDestination Map<TDestination>(object source) => GeneratedMappings.Map<TDestination>(source);");
            writer.WriteLine();
            writer.WriteLine("/// <inheritdoc/>");
            writer.WriteLine("public TDestination Map<TSource, TDestination>(TSource source) => GeneratedMappings.Map<TSource, TDestination>(source);");
            writer.WriteLine();
            writer.WriteLine("/// <inheritdoc/>");
            writer.WriteLine("public TDestination Map<TSource, TDestination>(TSource source, TDestination destination) => GeneratedMappings.Map<TSource, TDestination>(source, destination);");
        }
    }

    // Emitted only when the consumer references Microsoft.Extensions.DependencyInjection.Abstractions,
    // so AnvilMap.Abstractions itself never depends on it.
    private static void EmitServiceCollectionExtension(CodeWriter writer)
    {
        const string serviceCollection = "global::Microsoft.Extensions.DependencyInjection.IServiceCollection";

        writer.WriteLine();
        using (writer.Block("namespace Microsoft.Extensions.DependencyInjection"))
        {
            writer.Summary("Registers AnvilMap's generated <see cref=\"global::AnvilMap.IMapper\"/>.");
            using (writer.Block("internal static class AnvilMapServiceCollectionExtensions"))
            {
                writer.Summary("Registers <see cref=\"global::AnvilMap.IMapper\"/> as a singleton covering this project's generated mappings and those of the projects it references. Does nothing if an <see cref=\"global::AnvilMap.IMapper\"/> is already registered.");
                writer.WriteLine($"public static {serviceCollection} AddAnvilMap(this {serviceCollection} services)");
                using (writer.Block())
                {
                    writer.WriteLine("if (services is null) throw new global::System.ArgumentNullException(nameof(services));");
                    writer.WriteLine("global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddSingleton<global::AnvilMap.IMapper, global::AnvilMap.AnvilMapService>(services);");
                    writer.WriteLine("return services;");
                }
            }
        }
    }
}
