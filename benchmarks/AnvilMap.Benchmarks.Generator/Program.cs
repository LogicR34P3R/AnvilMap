using System.Diagnostics;
using AnvilMap.Benchmarks.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

const int Runs = 6;

System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;

var sizes = args.Length > 0 ? args.Select(int.Parse).ToArray() : new[] { 30, 100, 330 };
var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
    .Split(Path.PathSeparator)
    .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
    .ToArray();

Console.WriteLine($"Fastest of {Runs} runs. Each file holds {SyntheticProject.MappingsPerFile} mappings. Runtime columns are single cold measurements.");
Console.WriteLine();
Console.WriteLine("| Mappings | Generator run | Rerun after an edit | Generator allocations | Compiling the generated code | Generated code | Assembly | First mapping call | Kept alive | Then first IMapper call | Then first projection read |");
Console.WriteLine("|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");

foreach (var files in sizes)
{
    var trees = Enumerable.Range(0, files)
        .Select(i => CSharpSyntaxTree.ParseText(SyntheticProject.File(i), parseOptions, path: $"File{i}.cs"))
        .ToArray();
    var compilation = CSharpCompilation.Create(
        "Perf",
        trees,
        references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, optimizationLevel: OptimizationLevel.Release));

    double cold = double.MaxValue, edit = double.MaxValue, compileGenerated = double.MaxValue;
    long coldAllocated = long.MaxValue;
    var generatedBytes = 0;
    byte[]? image = null;

    for (var run = 0; run < Runs; run++)
    {
        GC.Collect();
        var allocatedBefore = GC.GetTotalAllocatedBytes(true);
        var stopwatch = Stopwatch.StartNew();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new AnvilMap.Generator.MappingSourceGenerator().AsSourceGenerator() },
            parseOptions: parseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: false));
        driver = driver.RunGenerators(compilation);
        cold = Math.Min(cold, stopwatch.Elapsed.TotalMilliseconds);
        coldAllocated = Math.Min(coldAllocated, GC.GetTotalAllocatedBytes(true) - allocatedBefore);

        var generatedTrees = driver.GetRunResult().GeneratedTrees;
        generatedBytes = generatedTrees.Sum(tree => tree.Length);
        var withGenerated = compilation.AddSyntaxTrees(generatedTrees);

        stopwatch.Restart();
        var withoutGenerated = compilation.Emit(Stream.Null);
        var plainEmit = stopwatch.Elapsed.TotalMilliseconds;

        using var stream = new MemoryStream();
        stopwatch.Restart();
        var emitted = withGenerated.Emit(stream);
        compileGenerated = Math.Min(compileGenerated, stopwatch.Elapsed.TotalMilliseconds - plainEmit);

        if (!emitted.Success)
        {
            throw new InvalidOperationException("The generated code didn't compile: " + emitted.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error));
        }

        image ??= stream.ToArray();

        var edited = compilation.ReplaceSyntaxTree(
            trees[0],
            CSharpSyntaxTree.ParseText(SyntheticProject.File(0, $"\n    public int Extra{run} {{ get; set; }}"), parseOptions, path: "File0.cs"));
        stopwatch.Restart();
        driver.RunGenerators(edited);
        edit = Math.Min(edit, stopwatch.Elapsed.TotalMilliseconds);
    }

    var runtime = RuntimeProbe.Measure(image!);

    Console.WriteLine(
        $"| {files * SyntheticProject.MappingsPerFile} | {cold:F0} ms | {edit:F0} ms | {coldAllocated / 1048576.0:F0} MB | {compileGenerated / 1000:F2} s " +
        $"| {generatedBytes / 1024} KB | {runtime.AssemblyBytes / 1024} KB | {runtime.FirstMappingCallMs:F0} ms | {runtime.RetainedMb:F1} MB " +
        $"| {runtime.FirstDispatcherCallMs:F0} ms | {runtime.FirstProjectionReadMs:F1} ms |");
}
