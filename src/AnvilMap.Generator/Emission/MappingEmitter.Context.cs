using System.Collections.Generic;
using System.Linq;

namespace AnvilMap.Generator;

internal static partial class MappingEmitter
{
    private static void EmitContextDispatchTables(CodeWriter writer, IReadOnlyCollection<MappingModel> contextMappings, ConsumerCapabilities capabilities)
    {
        var useFrozenDictionary = capabilities.CanUseFrozenDictionary;
        var dictionary = useFrozenDictionary ? "FrozenDictionary" : "Dictionary";
        var freeze = useFrozenDictionary ? ".ToFrozenDictionary()" : "";
        var nullable = capabilities.UseNullableReferenceTypes ? "?" : "";
        var nullValue = capabilities.UseNullableReferenceTypes ? "null!" : "null";

        var tables = writer.Block("private static class ContextDispatchTables");
        writer.WriteLine($"internal static readonly {dictionary}<(Type Source, Type Destination), Func<object, object, object>> MapWithContext =");
        using (writer.Indent())
        {
            writer.WriteLine("new Dictionary<(Type, Type), Func<object, object, object>>");
            using (writer.Block(closeSuffix: $"{freeze};"))
            {
                foreach (var mapping in contextMappings)
                {
                    var source = mapping.Source.FullyQualifiedName;
                    var destination = mapping.Destination.FullyQualifiedName;
                    var context = ContextCast(mapping, "c");

                    writer.WriteLine($"[(typeof({source}), typeof({destination}))] = (s, c) => (({source})s).{mapping.MethodName}({context}),");

                    if (mapping.Includes is { Count: > 0 } includes)
                    {
                        foreach (var include in includes.Where(i => i.Predicate is null))
                        {
                            writer.WriteLine($"[(typeof({include.DerivedSource.FullyQualifiedName}), typeof({destination}))] = (s, c) => (({source})s).{mapping.MethodName}({context}),");
                        }
                    }
                }
            }
        }

        writer.WriteLine();

        writer.WriteLine($"internal static readonly {dictionary}<(Type Source, Type Destination), Func<object, object, object, object>> MapIntoWithContext =");
        using (writer.Indent())
        {
            writer.WriteLine("new Dictionary<(Type, Type), Func<object, object, object, object>>");
            using (writer.Block(closeSuffix: $"{freeze};"))
            {
                foreach (var mapping in contextMappings)
                {
                    if (!mapping.SupportsUpdateInPlace)
                    {
                        continue;
                    }

                    var source = mapping.Source.FullyQualifiedName;
                    var destination = mapping.Destination.FullyQualifiedName;

                    writer.WriteLine($"[(typeof({source}), typeof({destination}))] = (s, d, c) => (({source})s).{mapping.MethodName}(({destination})d, {ContextCast(mapping, "c")}),");
                }
            }
        }

        tables.Dispose();
        writer.WriteLine();

        writer.WriteLine("private static Exception ContextMismatch(object context, Type expected, Type source, Type destination)");
        using (writer.Indent())
        {
            writer.WriteLine("=> new InvalidOperationException(\"The mapping from '\" + source + \"' to '\" + destination + \"' needs a context of type '\" + expected + \"', but was given a '\" + context.GetType() + \"'.\");");
        }

        writer.WriteLine();

        writer.Summary("Used by the generic dispatcher of this and referencing projects; call <see cref=\"global::AnvilMap.IMapper\"/> instead.");
        writer.WriteLine(EditorBrowsableNever);
        writer.WriteLine($"public static bool {GeneratorConstants.TryMapWithContextMethod}(object source, Type destinationType, object context, out object{nullable} result)");
        using (writer.Block())
        {
            writer.WriteLine("if (ContextDispatchTables.MapWithContext.TryGetValue((source.GetType(), destinationType), out var mapper))");
            using (writer.Block())
            {
                writer.WriteLine("result = mapper(source, context);");
                writer.WriteLine("return true;");
            }

            writer.WriteLine();
            writer.WriteLine($"result = {nullValue};");
            writer.WriteLine("return false;");
        }

        writer.WriteLine();

        writer.Summary("Used by the generic dispatcher of this and referencing projects; call <see cref=\"global::AnvilMap.IMapper\"/> instead.");
        writer.WriteLine(EditorBrowsableNever);
        writer.WriteLine($"public static bool {GeneratorConstants.TryMapIntoWithContextMethod}(object source, object destination, object context, out object{nullable} result)");
        using (writer.Block())
        {
            writer.WriteLine("if (ContextDispatchTables.MapIntoWithContext.TryGetValue((source.GetType(), destination.GetType()), out var mapper))");
            using (writer.Block())
            {
                writer.WriteLine("result = mapper(source, destination, context);");
                writer.WriteLine("return true;");
            }

            writer.WriteLine();
            writer.WriteLine($"result = {nullValue};");
            writer.WriteLine("return false;");
        }

        writer.WriteLine();
    }

    private static string ContextCast(MappingModel mapping, string variable)
    {
        var context = mapping.Context!.FullyQualifiedName;
        return $"{variable} is {context} typedContext ? typedContext : throw ContextMismatch({variable}, typeof({context}), typeof({mapping.Source.FullyQualifiedName}), typeof({mapping.Destination.FullyQualifiedName}))";
    }

    private static string ContextParameter(MappingModel mapping)
        => mapping.Context is null ? "" : $", {mapping.Context.FullyQualifiedName} context";

    private static string ContextArgument(MappingModel mapping)
        => mapping.Context is null ? "" : ", context";

    private static string ContextOnly(PropertyMappingModel property)
        => property.PassContext ? "context" : "";

    private static string ContextSuffix(PropertyMappingModel property)
        => property.PassContext ? ", context" : "";

    private static string ConverterCall(PropertyMappingModel property, string sourceExpression)
        => $"{property.MethodHostType!.FullyQualifiedName}.{property.ConverterMethodName}({sourceExpression}{(property.ConverterAcceptsContext ? ", context" : "")})";
}
