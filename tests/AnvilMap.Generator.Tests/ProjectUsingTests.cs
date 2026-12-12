namespace AnvilMap.Generator.Tests;

public class ProjectUsingTests
{
    private const string Model = @"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public enum Status { Active, Closed, Other }

public sealed class Ctx { public Dictionary<Status, string> Labels { get; } = new() { [Status.Active] = ""On"" }; }
";

    [Fact]
    public void ProjectionCallsTheProjectionMethod_ImperativeMappingTheConverter()
    {
        var result = GeneratorTestHelper.Run(Model + @"
[MapTo(typeof(OrderDto))]
[MapUsing(typeof(OrderDto), nameof(OrderDto.Label), nameof(ToLabel), ProjectUsing = nameof(ToLabelSql))]
public sealed class Order
{
    public Status Status { get; set; }
    private static readonly Dictionary<Status, string> Labels = new() { [Status.Active] = ""On"", [Status.Closed] = ""Off"" };
    public static string ToLabel(Order source) => Labels.TryGetValue(source.Status, out var label) ? label : ""?"";
    public static string ToLabelSql(Order source) => source.Status == Status.Active ? ""On"" : source.Status == Status.Closed ? ""Off"" : ""?"";
}
public sealed class OrderDto { public string Label { get; set; } = """"; }

public static class Scenario
{
    public static string Run()
    {
        var orders = new[] { new Order { Status = Status.Active }, new Order { Status = Status.Other } };
        var projected = string.Join("","", orders.AsQueryable().ProjectToOrderDto().Select(d => d.Label));
        return projected + ""|"" + orders[1].ToOrderDto().Label;
    }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("OrderToOrderDtoProjection = source => new global::Sample.OrderDto { Label = global::Sample.Order.ToLabelSql(source) };", result.GeneratedSource);
        Assert.Contains("destination.Label = global::Sample.Order.ToLabel(source);", result.GeneratedSource);
        Assert.Equal("On,?|?", (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!);
    }

    [Fact]
    public void InlineInProjection_InlinesTheProjectionMethod()
    {
        var result = GeneratorTestHelper.Run(Model + @"
[MapTo(typeof(OrderDto))]
[MapUsing(typeof(OrderDto), nameof(OrderDto.Label), nameof(ToLabel), ProjectUsing = nameof(ToLabelSql), InlineInProjection = true)]
public sealed class Order
{
    public Status Status { get; set; }
    public static string ToLabel(Order source) => source.Status.ToString();
    public static string ToLabelSql(Order source) => source.Status == Status.Active ? ""Active"" : ""Other"";
}
public sealed class OrderDto { public string Label { get; set; } = """"; }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("Label = (source).Status == global::Sample.Status.Active ? \"Active\" : \"Other\" };", result.GeneratedSource);
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM030");
    }

    [Fact]
    public void ContextConverterWithProjectionTwin_StaysInTheProjection()
    {
        var result = GeneratorTestHelper.Run(Model + @"
[MapTo(typeof(OrderDto), Context = typeof(Ctx))]
[MapUsing(typeof(OrderDto), nameof(OrderDto.Label), nameof(ToLabel), ProjectUsing = nameof(ToLabelSql))]
public sealed class Order
{
    public Status Status { get; set; }
    public static string ToLabel(Order source, Ctx context) => context.Labels.TryGetValue(source.Status, out var label) ? label : ""?"";
    public static string ToLabelSql(Order source) => source.Status == Status.Active ? ""On"" : ""?"";
}
public sealed class OrderDto { public string Label { get; set; } = """"; }

public static class Scenario
{
    public static string Run()
    {
        var order = new Order { Status = Status.Active };
        return new[] { order }.AsQueryable().ProjectToOrderDto().Single().Label + ""|"" + order.ToOrderDto(new Ctx()).Label;
    }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM034");
        Assert.Contains("Label = global::Sample.Order.ToLabelSql(source)", result.GeneratedSource);
        Assert.Equal("On|On", (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!);
    }

    [Theory]
    [InlineData("public static string ToLabelSql(Order source, Ctx context) => \"\";")]
    [InlineData("public static int ToLabelSql(Order source) => 0;")]
    [InlineData("")]
    public void InvalidProjectionMethod_ReportsAM009AndSkipsTheProperty(string projectionMethod)
    {
        var result = GeneratorTestHelper.Run(Model + $@"
[MapTo(typeof(OrderDto), Context = typeof(Ctx))]
[MapUsing(typeof(OrderDto), nameof(OrderDto.Label), nameof(ToLabel), ProjectUsing = ""ToLabelSql"")]
public sealed class Order
{{
    public static string ToLabel(Order source) => """";
    {projectionMethod}
}}
public sealed class OrderDto {{ public string Label {{ get; set; }} = """"; }}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM009" && d.GetMessage().Contains("ToLabelSql"));
        Assert.DoesNotContain("destination.Label =", result.GeneratedSource);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM009");
    }
}
