using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AnvilMap.Generator.Tests;

internal static class GeneratorTestHelper
{
    // The per-assembly class holding the To{Dest}() methods for the test compilation's assembly name.
    public const string MappingsClass = "AnvilMap.GeneratedMappings_AnvilMap_Generator_Tests_Target";

    // Exposed (not private) so tests that need to simulate a consumer compilation missing a
    // given BCL type - e.g. FrozenDictionaryFallbackTests, which removes whichever assembly
    // defines System.Collections.Frozen.FrozenDictionary to simulate a pre-.NET 8 consumer -
    // can start from the same base reference set instead of duplicating this logic.
    // Microsoft.Extensions.* (DependencyInjection, used by MultiAssemblyTests) is left out so the
    // default consumer has no DI and gets no AddAnvilMap(); tests that want it add it explicitly.
    public static readonly MetadataReference[] PlatformReferences =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => !Path.GetFileName(path).StartsWith("Microsoft.Extensions.", StringComparison.Ordinal))
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();

    public static GeneratorTestResult Run(string source)
        => Run(source, PlatformReferences.Append(MetadataReference.CreateFromFile(typeof(MapToAttribute).Assembly.Location)).ToArray());

    public static GeneratorTestResult Run(string source, MetadataReference[] references)
        => Run(source, references, new CSharpParseOptions(LanguageVersion.Latest));

    // The parseOptions overload exists for tests that need to simulate an older consumer
    // LangVersion (e.g. LanguageVersionFallbackTests) - it's passed to *both* the input syntax
    // tree and the generator driver, so the generated source is itself parsed/compiled under
    // that same version, matching what a real consumer's build would actually experience
    // (their compiler parses every file in the compilation, generator-added or not, under one
    // project-wide LangVersion).
    public static GeneratorTestResult Run(string source, IReadOnlyDictionary<string, string> buildProperties)
        => Run(
            source,
            PlatformReferences.Append(MetadataReference.CreateFromFile(typeof(MapToAttribute).Assembly.Location)).ToArray(),
            new CSharpParseOptions(LanguageVersion.Latest),
            buildProperties);

    public static GeneratorTestResult Run(
        string source,
        MetadataReference[] references,
        CSharpParseOptions parseOptions,
        IReadOnlyDictionary<string, string>? buildProperties = null)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source, parseOptions);

        // NullableContextOptions.Enable is itself invalid (CS8630) below C# 8 - mirrors the
        // same constraint the generator's own useNullableReferenceTypes detection is built
        // around, just applied to this test compilation's options rather than generated output.
        var nullableContextOptions = parseOptions.LanguageVersion >= LanguageVersion.CSharp8
            ? NullableContextOptions.Enable
            : NullableContextOptions.Disable;

        var compilation = CSharpCompilation.Create(
            "AnvilMap.Generator.Tests.Target",
            new[] { syntaxTree },
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: nullableContextOptions));

        var driver = CSharpGeneratorDriver.Create(
                new[] { new MappingSourceGenerator().AsSourceGenerator() },
                parseOptions: parseOptions,
                optionsProvider: new BuildPropertiesProvider(buildProperties))
            .RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out _);

        var runResult = driver.GetRunResult();

        var generatedSource = runResult.Results
            .SelectMany(r => r.GeneratedSources)
            .FirstOrDefault(s => s.HintName == "GeneratedMappings.g.cs")
            .SourceText?.ToString();

        var compilationDiagnostics = outputCompilation.GetDiagnostics();
        Assembly? assembly = null;

        if (!compilationDiagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            using var stream = new MemoryStream();
            var emitResult = outputCompilation.Emit(stream);

            if (emitResult.Success)
            {
                assembly = Assembly.Load(stream.ToArray());
            }
        }

        return new GeneratorTestResult(
            generatedSource,
            runResult.Diagnostics,
            compilationDiagnostics,
            assembly);
    }

    // Checks both diagnostic streams a real consumer's build fails on: compiler errors on the
    // generated file (CompilationDiagnostics), and this generator's own Error-severity
    // diagnostics not explicitly expected here (GeneratorDiagnostics) - a separate channel most
    // tests used to skip, letting a spurious one ship unnoticed.
    public static void AssertNoUnexpectedErrors(GeneratorTestResult result, params string[] expectedGeneratorErrorIds)
    {
        var compileErrors = result.CompilationDiagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.True(compileErrors.Count == 0, string.Join("\n", compileErrors.Select(e => e.ToString())));

        var unexpectedGeneratorErrors = result.GeneratorDiagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error && !expectedGeneratorErrorIds.Contains(d.Id))
            .ToList();
        Assert.True(unexpectedGeneratorErrors.Count == 0, string.Join("\n", unexpectedGeneratorErrors.Select(e => e.ToString())));
    }
    private sealed class BuildPropertiesProvider : AnalyzerConfigOptionsProvider
    {
        private static readonly AnalyzerConfigOptions Empty = new Options(new Dictionary<string, string>());

        public BuildPropertiesProvider(IReadOnlyDictionary<string, string>? buildProperties)
            => GlobalOptions = new Options((buildProperties ?? new Dictionary<string, string>())
                .ToDictionary(p => "build_property." + p.Key, p => p.Value));

        public override AnalyzerConfigOptions GlobalOptions { get; }

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Empty;
    }

    private sealed class Options : AnalyzerConfigOptions
    {
        private readonly IReadOnlyDictionary<string, string> _values;

        public Options(IReadOnlyDictionary<string, string> values) => _values = values;

        public override bool TryGetValue(string key, out string value)
            => _values.TryGetValue(key, out value!);
    }
}
