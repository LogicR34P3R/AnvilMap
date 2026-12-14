using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal sealed record ReferencedMapping(string MappingsClass, bool SupportsUpdateInPlace, string MethodName, string? ProjectionField = null);

// The mappings other projects generated, read from their [GeneratedMappings]-marked classes, so
// this project can call them for nested properties and chain to their dispatcher tables.
internal sealed class ReferencedMappings
{
    public static readonly ReferencedMappings None = new(new List<string>(), new List<string>(), new List<string>(), new Dictionary<(string, string), ReferencedMapping>());

    private readonly Dictionary<(string Source, string Destination), ReferencedMapping> _mappings;

    private ReferencedMappings(List<string> classes, List<string> projectionClasses, List<string> contextClasses, Dictionary<(string, string), ReferencedMapping> mappings)
    {
        Classes = classes;
        ProjectionClasses = projectionClasses;
        ContextClasses = contextClasses;
        _mappings = mappings;
    }

    // Fully qualified, in assembly-name order so the generated dispatcher is deterministic.
    public IReadOnlyList<string> Classes { get; }

    public IReadOnlyList<string> ProjectionClasses { get; }

    public IReadOnlyList<string> ContextClasses { get; }

    public bool TryGet(string source, string destination, out ReferencedMapping mapping)
        => _mappings.TryGetValue((source, destination), out mapping!);

    public static string MappingsClassName(string? assemblyName)
    {
        var builder = new StringBuilder(GeneratorConstants.MappingsClassPrefix);

        foreach (var c in assemblyName ?? "")
        {
            builder.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        }

        return builder.ToString();
    }

    public static ReferencedMappings From(Compilation compilation)
    {
        var classes = new List<string>();
        var projectionClasses = new List<string>();
        var contextClasses = new List<string>();
        var mappings = new Dictionary<(string, string), ReferencedMapping>();

        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols.OrderBy(a => a.Name, System.StringComparer.Ordinal))
        {
            var mappingsClass = assembly.GetTypeByMetadataName("AnvilMap." + MappingsClassName(assembly.Name));

            if (mappingsClass is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } ||
                !mappingsClass.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.GeneratedMappingsAttribute))
            {
                continue;
            }

            var className = TypeModel.From(mappingsClass).FullyQualifiedName;
            classes.Add(className);

            if (mappingsClass.GetMembers(GeneratorConstants.TryProjectToMethod).OfType<IMethodSymbol>().Any(m => m is { IsStatic: true, DeclaredAccessibility: Accessibility.Public }))
            {
                projectionClasses.Add(className);
            }

            if (mappingsClass.GetMembers(GeneratorConstants.TryMapWithContextMethod).OfType<IMethodSymbol>().Any(m => m is { IsStatic: true, DeclaredAccessibility: Accessibility.Public }))
            {
                contextClasses.Add(className);
            }

            var projectionFields = mappingsClass.GetMembers()
                .OfType<IFieldSymbol>()
                .Where(f => f is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && IsProjectionType(f.Type))
                .GroupBy(f => ProjectionKey((INamedTypeSymbol)f.Type))
                .ToDictionary(g => g.Key, g => g.First().Name);

            var methods = mappingsClass.GetMembers()
                .OfType<IMethodSymbol>()
                .Where(m => m is { IsExtensionMethod: true, DeclaredAccessibility: Accessibility.Public } &&
                            m.ReturnType is INamedTypeSymbol returnType &&
                            !IsQueryable(returnType))
                .ToList();

            foreach (var method in methods.Where(m => m.Parameters.Length == 1))
            {
                var source = method.Parameters[0].Type;
                var supportsUpdateInPlace = methods.Any(m =>
                    m.Name == method.Name &&
                    m.Parameters.Length == 2 &&
                    SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, source) &&
                    SymbolEqualityComparer.Default.Equals(m.Parameters[1].Type, method.ReturnType));

                var key = (TypeModel.From(source).FullyQualifiedName, TypeModel.From(method.ReturnType).FullyQualifiedName);

                if (!mappings.ContainsKey(key))
                {
                    mappings[key] = new ReferencedMapping(
                        className,
                        supportsUpdateInPlace,
                        method.Name,
                        projectionFields.TryGetValue(key, out var projectionField) ? projectionField : null);
                }
            }
        }

        return classes.Count == 0 ? None : new ReferencedMappings(classes, projectionClasses, contextClasses, mappings);
    }

    private static bool IsQueryable(INamedTypeSymbol type)
        => type.OriginalDefinition.ToDisplayString() == "System.Linq.IQueryable<T>";

    private static bool IsProjectionType(ITypeSymbol type)
        => type is INamedTypeSymbol { TypeArguments.Length: 1 } expression &&
           expression.TypeArguments[0] is INamedTypeSymbol { TypeArguments.Length: 2 } function &&
           expression is { MetadataName: "Expression`1", ContainingNamespace: { Name: "Expressions", ContainingNamespace: { Name: "Linq", ContainingNamespace: { Name: "System" } } } } &&
           function is { MetadataName: "Func`2", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };

    private static (string Source, string Destination) ProjectionKey(INamedTypeSymbol expressionType)
    {
        var function = (INamedTypeSymbol)expressionType.TypeArguments[0];
        return (TypeModel.From(function.TypeArguments[0]).FullyQualifiedName, TypeModel.From(function.TypeArguments[1]).FullyQualifiedName);
    }
}
