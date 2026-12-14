using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;

namespace AnvilMap.Generator.Tests;

public class MultiAssemblyTests
{
    private const string LibASource = """
        using AnvilMap;
        namespace LibA;
        [MapTo(typeof(AddressDto))]
        public sealed class Address { public string City { get; set; } = ""; }
        public sealed class AddressDto { public string City { get; set; } = ""; }

        [MapTo(typeof(TokenDto))]
        public sealed class Token { public string Value { get; set; } = ""; }
        public sealed class TokenDto { public string Value { get; init; } = ""; }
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
        Assert.Equal("rome", Read(Invoke(libA.Image, libB.Compilation), "City"));
    }

    [Fact]
    public void GeneratedTypes_NoLongerCollide()
    {
        var (_, libB) = BuildPair($$"""
            using AnvilMap;
            namespace LibB;
            {{LibBOwnMapping}}
            """);

        AssertNoCompileErrors(libB.Compilation);
        Assert.DoesNotContain(libB.Compilation.GetDiagnostics(), d => d.Id == "CS0436");
        Assert.Contains("public static class GeneratedMappings_LibB", libB.GeneratedSource);
        Assert.Contains("internal static class GeneratedMappings", libB.GeneratedSource);
        Assert.Contains("internal sealed class AnvilMapService", libB.GeneratedSource);
    }

    [Fact]
    public void NestedAndElementPropertiesUsingAReferencedMapping_AreMapped()
    {
        var (libA, libB) = BuildPair("""
            using System.Collections.Generic;
            using AnvilMap;
            using LibA;
            namespace LibB;
            [MapTo(typeof(UserDto))]
            public sealed class User
            {
                public Address HomeAddress { get; set; } = new();
                public List<Address> Others { get; set; } = new();
            }
            public sealed class UserDto
            {
                public AddressDto HomeAddress { get; set; } = new();
                public List<AddressDto> Others { get; set; } = new();
            }
            public static class Calls
            {
                public static object Invoke(Address a) => new User { HomeAddress = a, Others = { a, a } }.ToUserDto();
            }
            """);

        AssertNoCompileErrors(libB.Compilation);
        Assert.DoesNotContain(libB.GeneratorDiagnostics, d => d.Id == "AM003");
        Assert.Contains("source.HomeAddress.ToAddressDto()", libB.GeneratedSource);

        var dto = Invoke(libA.Image, libB.Compilation)!;
        Assert.Equal("rome", Read(Read(dto, "HomeAddress")!, "City"));
        Assert.Equal(2, ((System.Collections.ICollection)Read(dto, "Others")!).Count);
    }

    [Fact]
    public void ReferencedMappingWithCustomMethodName_IsCalledByThatName()
    {
        var (libA, libB) = BuildPair("""
            using AnvilMap;
            using LibA;
            namespace LibB;
            [MapTo(typeof(UserDto), UpdateNestedInPlace = true)]
            public sealed class User { public Address HomeAddress { get; set; } = new(); }
            public sealed class UserDto { public AddressDto HomeAddress { get; set; } = new(); }
            public static class Calls
            {
                public static object Invoke(Address a)
                {
                    var existing = new AddressDto();
                    var dto = new UserDto { HomeAddress = existing };
                    new User { HomeAddress = a }.ToUserDto(dto);
                    return ReferenceEquals(dto.HomeAddress, existing) ? GeneratedMappings.Map<AddressDto>(a) : new AddressDto();
                }
            }
            """, libASource: LibASource.Replace("[MapTo(typeof(AddressDto))]", "[MapTo(typeof(AddressDto), MethodName = \"ToAddressView\")]"));

        AssertNoCompileErrors(libB.Compilation);
        Assert.Contains("source.HomeAddress.ToAddressView(", libB.GeneratedSource);
        Assert.DoesNotContain(libB.GeneratorDiagnostics, d => d.Id == "AM032" && d.GetMessage().Contains("HomeAddress"));
        Assert.Equal("rome", Read(Invoke(libA.Image, libB.Compilation), "City"));
    }

    [Fact]
    public void Projection_InlinesReferencedNestedAndElementProjections()
    {
        var (libA, libB) = BuildPair("""
            using System.Collections.Generic;
            using System.Linq;
            using AnvilMap;
            using LibA;
            namespace LibB;
            [MapTo(typeof(UserDto))]
            public sealed class User
            {
                public string Name { get; set; } = "";
                public Address HomeAddress { get; set; } = new();
                public Address? MailingAddress { get; set; }
                public List<Address> Others { get; set; } = new();
            }
            public sealed class UserDto
            {
                public string Name { get; set; } = "";
                public AddressDto HomeAddress { get; set; } = new();
                public AddressDto? MailingAddress { get; set; }
                public List<AddressDto> Others { get; set; } = new();
            }
            public static class Calls
            {
                public static object Invoke(Address a)
                {
                    var users = new[]
                    {
                        new User { Name = "x", HomeAddress = a, MailingAddress = a, Others = { a, a } },
                        new User { Name = "y", HomeAddress = a },
                    };
                    var projected = users.AsQueryable().ProjectToUserDto().ToList();
                    var text = string.Join(",", projected.Select(d => $"{d.Name}:{d.HomeAddress.City}/{d.MailingAddress?.City ?? "null"}/{string.Join("+", d.Others.Select(o => o.City))}"));
                    return text + "|" + GeneratedMappings_LibB.UserToUserDtoProjection;
                }
            }
            """);

        AssertNoCompileErrors(libB.Compilation);
        AssertNoGeneratedWarnings(libB.Compilation);
        Assert.DoesNotContain(libB.GeneratorDiagnostics, d => d.Id == "AM040");
        Assert.Contains("HomeAddress = InlineReferencedProjection(global::AnvilMap.GeneratedMappings_LibA.AddressToAddressDtoProjection, source.HomeAddress)", libB.GeneratedSource);
        Assert.Contains("UserToUserDtoProjection = ExpandReferencedProjections<global::LibB.User, global::LibB.UserDto>(source => ", libB.GeneratedSource);

        var result = (string)Invoke(libA.Image, libB.Compilation)!;
        var (values, expression) = (result.Split('|')[0], result.Split('|')[1]);
        Assert.Equal("x:rome/rome/rome+rome,y:rome/null/", values);
        Assert.DoesNotContain("InlineReferencedProjection", expression);
        Assert.Contains("HomeAddress = new AddressDto() {City = source.HomeAddress.City}", expression);
    }

    [Fact]
    public void Projection_LeavesOutAReferencedMappingWithoutAProjection_WithAM040()
    {
        var (_, libB) = BuildPair("""
            using AnvilMap;
            using LibA;
            namespace LibB;
            [MapTo(typeof(HolderDto))]
            public sealed class Holder { public string Name { get; set; } = ""; public Node Root { get; set; } = new(); }
            public sealed class HolderDto { public string Name { get; set; } = ""; public NodeDto Root { get; set; } = new(); }
            """, libASource: LibASource + """

            [MapTo(typeof(NodeDto))]
            public sealed class Node { public string Name { get; set; } = ""; public Node? Parent { get; set; } }
            public sealed class NodeDto { public string Name { get; set; } = ""; public NodeDto? Parent { get; set; } }
            """);

        AssertNoCompileErrors(libB.Compilation);
        var gap = Assert.Single(libB.GeneratorDiagnostics, d => d.Id == "AM040");
        Assert.Contains("'Root'", gap.GetMessage());
        Assert.Contains("GeneratedMappings_LibA", gap.GetMessage());
        Assert.Contains("new global::LibB.HolderDto { Name = source.Name }", libB.GeneratedSource);
        Assert.DoesNotContain("ExpandReferencedProjections", libB.GeneratedSource);
    }

    [Fact]
    public void UpdateNestedInPlace_UsesTheReferencedTwoArgOverload_OrReportsWhenThereIsNone()
    {
        var (libA, libB) = BuildPair("""
            using AnvilMap;
            using LibA;
            namespace LibB;
            [MapTo(typeof(UserDto), UpdateNestedInPlace = true)]
            public sealed class User { public Address HomeAddress { get; set; } = new(); public Token Token { get; set; } = new(); }
            public sealed class UserDto { public AddressDto HomeAddress { get; set; } = new(); public TokenDto Token { get; set; } = new(); }
            public static class Calls
            {
                public static object Invoke(Address a)
                {
                    var existing = new AddressDto();
                    var dto = new UserDto { HomeAddress = existing };
                    new User { HomeAddress = a }.ToUserDto(dto);
                    return ReferenceEquals(dto.HomeAddress, existing) ? existing : new AddressDto();
                }
            }
            """);

        AssertNoCompileErrors(libB.Compilation);
        Assert.Equal("rome", Read(Invoke(libA.Image, libB.Compilation), "City"));
        Assert.Contains(libB.GeneratorDiagnostics, d => d.Id == "AM032" && d.GetMessage().Contains("Token"));
    }

    [Fact]
    public void Dispatcher_CoversReferencedMappings()
    {
        var (libA, libB) = BuildPair($$"""
            using AnvilMap;
            using LibA;
            namespace LibB;
            {{LibBOwnMapping}}
            public static class Calls
            {
                public static object Invoke(Address a)
                {
                    IMapper mapper = new AnvilMapService();
                    var viaService = mapper.Map<AddressDto>(a);
                    var viaStatic = GeneratedMappings.Map<Address, AddressDto>(a);
                    var tag = GeneratedMappings.Map<TagDto>(new Tag { Name = "t" });
                    return new AddressDto { City = viaService.City + viaStatic.City + tag.Name };
                }
            }
            """);

        AssertNoCompileErrors(libB.Compilation);
        Assert.Equal("romeromet", Read(Invoke(libA.Image, libB.Compilation), "City"));
    }

    [Fact]
    public void ProjectedTo_CoversReferencedProjections()
    {
        var (libA, libB) = BuildPair($$"""
            using System.Linq;
            using AnvilMap;
            using LibA;
            namespace LibB;
            {{LibBOwnMapping}}
            public static class Calls
            {
                public static object Invoke(Address a)
                {
                    IMapper mapper = new AnvilMapService();
                    var viaExtension = new[] { a }.AsQueryable().ProjectedTo<AddressDto>().Single();
                    var viaService = mapper.ProjectedTo<AddressDto>(new[] { a }.AsQueryable()).Single();
                    var own = new[] { new Tag { Name = "t" } }.AsQueryable().ProjectedTo<TagDto>().Single();
                    return new AddressDto { City = viaExtension.City + viaService.City + own.Name };
                }
            }
            """);

        AssertNoCompileErrors(libB.Compilation);
        Assert.Equal("romeromet", Read(Invoke(libA.Image, libB.Compilation), "City"));
    }

    [Fact]
    public void ReferencingAssemblyWithoutOwnMappings_StillGetsADispatcherForReferencedOnes()
    {
        var (libA, libB) = BuildPair("""
            using AnvilMap;
            using LibA;
            namespace LibB;
            public static class Calls
            {
                public static object Invoke(Address a) => GeneratedMappings.Map<AddressDto>(a);
            }
            """);

        AssertNoCompileErrors(libB.Compilation);
        Assert.DoesNotContain("GeneratedMappings_LibB", libB.GeneratedSource);
        Assert.Equal("rome", Read(Invoke(libA.Image, libB.Compilation), "City"));
    }

    [Fact]
    public void AddAnvilMap_RegistersAnIMapperCoveringReferencedMappings()
    {
        var (libA, libB) = BuildPair($$"""
            using AnvilMap;
            using LibA;
            using Microsoft.Extensions.DependencyInjection;
            namespace LibB;
            {{LibBOwnMapping}}
            public static class Calls
            {
                public static object Invoke(Address a)
                {
                    var services = new ServiceCollection().AddAnvilMap().AddAnvilMap();
                    using var provider = services.BuildServiceProvider();
                    return services.Count == 1 ? provider.GetRequiredService<IMapper>().Map<AddressDto>(a) : new AddressDto();
                }
            }
            """, withDependencyInjection: true);

        AssertNoCompileErrors(libB.Compilation);
        Assert.Equal("rome", Read(Invoke(libA.Image, libB.Compilation), "City"));
    }

    [Fact]
    public void AddAnvilMap_IsNotEmittedWithoutDependencyInjection()
    {
        var (_, libB) = BuildPair($$"""
            using AnvilMap;
            namespace LibB;
            {{LibBOwnMapping}}
            """);

        Assert.DoesNotContain("AddAnvilMap", libB.GeneratedSource);
    }

    private static ((byte[] Image, Compilation Compilation) LibA, (Compilation Compilation, IReadOnlyList<Diagnostic> GeneratorDiagnostics, string GeneratedSource) LibB) BuildPair(
        string libBSource, bool withDependencyInjection = false, string libASource = LibASource)
    {
        var (libA, _, _) = RunGenerator("LibA", libASource, BaseReferences);
        AssertNoCompileErrors(libA);

        using var stream = new MemoryStream();
        Assert.True(libA.Emit(stream).Success);
        var image = stream.ToArray();

        var libBReferences = BaseReferences.Append(MetadataReference.CreateFromImage(image));
        if (withDependencyInjection)
        {
            libBReferences = libBReferences
                .Append(MetadataReference.CreateFromFile(typeof(IServiceCollection).Assembly.Location))
                .Append(MetadataReference.CreateFromFile(typeof(ServiceProvider).Assembly.Location));
        }

        var libB = RunGenerator("LibB", libBSource, libBReferences.ToArray());

        return ((image, libA), libB);
    }

    private static (Compilation Compilation, IReadOnlyList<Diagnostic> GeneratorDiagnostics, string GeneratedSource) RunGenerator(
        string assemblyName, string source, MetadataReference[] references)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            new[] { CSharpSyntaxTree.ParseText(source, ParseOptions) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var driver = CSharpGeneratorDriver.Create(new[] { new MappingSourceGenerator().AsSourceGenerator() }, parseOptions: ParseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var runResult = driver.GetRunResult();
        var generated = runResult.Results.SelectMany(r => r.GeneratedSources).Select(s => s.SourceText.ToString()).FirstOrDefault() ?? "";

        return (output, runResult.Diagnostics, generated);
    }

    private static object? Invoke(byte[] libAImage, Compilation libB)
    {
        using var stream = new MemoryStream();
        var emitResult = libB.Emit(stream);
        Assert.True(emitResult.Success, string.Join("\n", emitResult.Diagnostics));

        var context = new AssemblyLoadContext(nameof(MultiAssemblyTests), isCollectible: true);
        try
        {
            var libA = context.LoadFromStream(new MemoryStream(libAImage));
            context.Resolving += (_, name) => name.Name == "LibA" ? libA : null;
            var libBAssembly = context.LoadFromStream(new MemoryStream(stream.ToArray()));

            var address = Activator.CreateInstance(libA.GetType("LibA.Address")!)!;
            address.GetType().GetProperty("City")!.SetValue(address, "rome");

            return libBAssembly.GetType("LibB.Calls")!.GetMethod("Invoke")!.Invoke(null, new[] { address });
        }
        finally
        {
            context.Unload();
        }
    }

    private static object? Read(object? instance, string property)
        => instance!.GetType().GetProperty(property)!.GetValue(instance);

    private static void AssertNoGeneratedWarnings(Compilation compilation)
    {
        var warnings = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true)
            .ToList();
        Assert.True(warnings.Count == 0, string.Join("\n", warnings));
    }

    private static void AssertNoCompileErrors(Compilation compilation)
    {
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }
}
