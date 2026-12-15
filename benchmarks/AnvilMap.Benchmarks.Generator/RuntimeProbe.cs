using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;

namespace AnvilMap.Benchmarks.Generator;

public sealed record RuntimeResult(
    long AssemblyBytes,
    double FirstMappingCallMs,
    double RetainedMb,
    double FirstDispatcherCallMs,
    double FirstProjectionReadMs,
    double SecondMappingCallMs);

public static class RuntimeProbe
{
    public static RuntimeResult Measure(byte[] image)
    {
        var context = new AssemblyLoadContext("anvilmap-perf", isCollectible: true);

        try
        {
            var assembly = context.LoadFromStream(new MemoryStream(image));
            var source = Activator.CreateInstance(assembly.GetType("Perf.Order0")!)!;
            var destination = assembly.GetType("Perf.Order0Dto")!;
            var mappings = assembly.GetType("AnvilMap.GeneratedMappings_Perf")!;
            var toDto = mappings.GetMethods().First(m => m.Name == "ToOrder0Dto" && m.GetParameters().Length == 1);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            var heapBefore = GC.GetTotalMemory(true);

            var first = Time(() => toDto.Invoke(null, new[] { source }));
            var retained = Math.Max(0, GC.GetTotalMemory(true) - heapBefore) / 1048576.0;
            var second = Time(() => toDto.Invoke(null, new[] { source }));

            var service = Activator.CreateInstance(assembly.GetType("AnvilMap.AnvilMapService")!)!;
            var map = typeof(IMapper).GetMethod(nameof(IMapper.Map), 1, new[] { typeof(object) })!.MakeGenericMethod(destination);
            var dispatcher = Time(() => map.Invoke(service, new[] { source }));

            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
            var projection = (MemberInfo?)mappings.GetField("Order0ToOrder0DtoProjection", flags)
                ?? mappings.GetProperty("Order0ToOrder0DtoProjection", flags)
                ?? throw new InvalidOperationException("Order0ToOrder0DtoProjection wasn't generated.");
            var projectionRead = Time(() => _ = projection is FieldInfo field ? field.GetValue(null) : ((PropertyInfo)projection).GetValue(null));

            return new RuntimeResult(image.Length, first, retained, dispatcher, projectionRead, second);
        }
        finally
        {
            context.Unload();
        }
    }

    private static double Time(Action action)
    {
        var stopwatch = Stopwatch.StartNew();
        action();
        return stopwatch.Elapsed.TotalMilliseconds;
    }
}
