using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AnvilMap.Generator.Tests;

public class MultiAssemblyTests
{
    private const string LibASource = """
        using AnvilMap;
        namespace LibA;
        [MapTo(typeof(AddressDto))]
        public sealed class Address { public string City { get; set; } = ""; }
        public sealed class AddressDto { public string City { get; set; } = ""; }
        """;

    private const string LibBOwnMapping = """
        [MapTo(typeof(TagDto))]
        public sealed class Tag { public string Name { get; set; } = ""; }
        public sealed class TagDto { public string Name { get; set; } = ""; }
        """;

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    private static readonly MetadataReference[] BaseReferences = GeneratorTestHelper.PlatformReferences
        .Append(MetadataReference.CreateFromFile(typeof(MapToAttribute).Assembly.Location))
        .ToArray();

    [Fact]
    public void ReferencingAssembly_CanCallReferencedMappingExtensionDirectly()
    {
        var (libA, libB) = BuildPair($$"""
            using AnvilMap;
            using LibA;
            namespace LibB;
            {{LibBOwnMapping}}
            public static class Calls
            {
                public static object Invoke(Address a) => a.ToAddressDto();
            }
            """);

        AssertNoCompileErrors(libB.Compilation);

        var result = InvokeCalls(libA.Image, libB.Compilation, out var addressDtoType);
        Assert.IsType(addressDtoType, result);
    }

    [Fact]
    public void ReferencingAssembly_NestedPropertyUsingReferencedMapping_IsReportedAsUnmappable()
    {
        var (_, libB) = BuildPair("""
            using AnvilMap;
            using LibA;
            namespace LibB;
            [MapTo(typeof(UserDto))]
            public sealed class User { public Address HomeAddress { get; set; } = new(); }
            public sealed class UserDto { public AddressDto HomeAddress { get; set; } = new(); }
            """);

        Assert.Contains(libB.GeneratorDiagnostics, d => d.Id == "AM003" && d.GetMessage().Contains("HomeAddress"));
    }

    [Fact]
    public void ReferencingAssembly_DispatcherDoesNotCoverReferencedMappings()
    {
        var (libA, libB) = BuildPair($$"""
            using AnvilMap;
            using LibA;
            namespace LibB;
            {{LibBOwnMapping}}
            public static class Calls
            {
                public static object Invoke(Address a) => GeneratedMappings.Map<Address, AddressDto>(a);
            }
            """);

        var exception = Assert.Throws<TargetInvocationException>(() => InvokeCalls(libA.Image, libB.Compilation, out _));
        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }

    [Fact]
    public void BothAssembliesGenerating_ReportsGeneratedTypeConflictWarnings()
    {
        var (_, libB) = BuildPair($$"""
            using AnvilMap;
            namespace LibB;
            {{LibBOwnMapping}}
            """);

        var conflicts = libB.Compilation.GetDiagnostics().Where(d => d.Id == "CS0436").ToList();
        Assert.Contains(conflicts, d => d.GetMessage().Contains("GeneratedMappings"));
    }

    [Fact]
    public void ReferencingAssemblyWithoutOwnMappings_HasNoConflicts()
    {
        var (_, libB) = BuildPair("""
            using AnvilMap;
            using LibA;
            namespace LibB;
            public static class Calls
            {
                public static object Invoke(Address a) => a.ToAddressDto();
            }
            """);

        AssertNoCompileErrors(libB.Compilation);
        Assert.DoesNotContain(libB.Compilation.GetDiagnostics(), d => d.Id == "CS0436");
    }

    private static ((byte[] Image, Compilation Compilation) LibA, (Compilation Compilation, IReadOnlyList<Diagnostic> GeneratorDiagnostics) LibB) BuildPair(string libBSource)
    {
        var (libA, _) = RunGenerator("LibA", LibASource, BaseReferences);
        AssertNoCompileErrors(libA);

        using var stream = new MemoryStream();
        Assert.True(libA.Emit(stream).Success);
        var image = stream.ToArray();

        var libBReferences = BaseReferences.Append(MetadataReference.CreateFromImage(image)).ToArray();
        var (libB, libBGeneratorDiagnostics) = RunGenerator("LibB", libBSource, libBReferences);

        return ((image, libA), (libB, libBGeneratorDiagnostics));
    }

    private static (Compilation Compilation, IReadOnlyList<Diagnostic> GeneratorDiagnostics) RunGenerator(
        string assemblyName, string source, MetadataReference[] references)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            new[] { CSharpSyntaxTree.ParseText(source, ParseOptions) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var driver = CSharpGeneratorDriver.Create(new[] { new MappingSourceGenerator().AsSourceGenerator() }, parseOptions: ParseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return (output, driver.GetRunResult().Diagnostics);
    }

    private static object? InvokeCalls(byte[] libAImage, Compilation libB, out Type addressDtoType)
    {
        using var stream = new MemoryStream();
        Assert.True(libB.Emit(stream).Success);

        var context = new AssemblyLoadContext(nameof(MultiAssemblyTests), isCollectible: true);
        try
        {
            var libA = context.LoadFromStream(new MemoryStream(libAImage));
            context.Resolving += (_, name) => name.Name == "LibA" ? libA : null;
            var libBAssembly = context.LoadFromStream(new MemoryStream(stream.ToArray()));

            addressDtoType = libA.GetType("LibA.AddressDto")!;
            var address = Activator.CreateInstance(libA.GetType("LibA.Address")!)!;

            return libBAssembly.GetType("LibB.Calls")!.GetMethod("Invoke")!.Invoke(null, new[] { address });
        }
        finally
        {
            context.Unload();
        }
    }

    private static void AssertNoCompileErrors(Compilation compilation)
    {
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }
}
