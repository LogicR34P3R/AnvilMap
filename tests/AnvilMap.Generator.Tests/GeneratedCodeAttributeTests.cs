using System.CodeDom.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;

namespace AnvilMap.Generator.Tests;

public class GeneratedCodeAttributeTests
{
    private const string Source = @"
using AnvilMap;

namespace Sample;

[MapTo(typeof(UserDto))]
public sealed class User { public string Name { get; set; } = """"; }
public sealed class UserDto { public string Name { get; set; } = """"; }

public static class Calls
{
    public static UserDto Direct(User user) => GeneratedMappings.Map<User, UserDto>(user);
}
";

    [Fact]
    public void EveryGeneratedType_IsMarkedAsGeneratedCode_AndExcludedFromCoverage()
    {
        var references = GeneratorTestHelper.PlatformReferences
            .Append(MetadataReference.CreateFromFile(typeof(MapToAttribute).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(IServiceCollection).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions).Assembly.Location))
            .ToArray();

        var result = GeneratorTestHelper.Run(
            Source,
            references,
            new CSharpParseOptions(LanguageVersion.Preview)
                .WithFeatures(new[] { new KeyValuePair<string, string>("InterceptorsNamespaces", "AnvilMap") }));

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        var version = typeof(MappingSourceGenerator).Assembly.GetName().Version!.ToString(3);
        var marker = $"[global::System.CodeDom.Compiler.GeneratedCode(\"AnvilMap.Generator\", \"{version}\")]";
        foreach (var declaration in new[]
                 {
                     "public static class GeneratedMappings_AnvilMap_Generator_Tests_Target",
                     "internal static class GeneratedMappings",
                     "internal sealed class AnvilMapService",
                     "internal static class AnvilMapServiceCollectionExtensions",
                     "file static class Interceptors",
                     "file sealed class InterceptsLocationAttribute",
                 })
        {
            var index = result.GeneratedSource!.IndexOf(declaration, StringComparison.Ordinal);
            Assert.True(index >= 0, $"'{declaration}' not generated");
            var linesBefore = result.GeneratedSource[..index].TrimEnd().Split('\n').TakeLast(2).Select(l => l.Trim()).ToArray();
            Assert.Equal(new[] { marker, "[global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]" }, linesBefore);
        }

        foreach (var typeName in new[] { "AnvilMap.GeneratedMappings_AnvilMap_Generator_Tests_Target", "AnvilMap.GeneratedMappings", "AnvilMap.AnvilMapService" })
        {
            var type = result.Assembly!.GetType(typeName)!;
            Assert.NotNull(type.GetCustomAttributes(typeof(GeneratedCodeAttribute), false).SingleOrDefault());
            Assert.NotNull(type.GetCustomAttributes(typeof(System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute), false).SingleOrDefault());
        }
    }
}
